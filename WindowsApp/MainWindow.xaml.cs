//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

using Microsoft.Extensions.Configuration;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using Windows.ApplicationModel;

namespace PresenceLightApp;

public sealed partial class MainWindow : WinUIEx.WindowEx
{
    CancellationTokenSource Cts = new();
    MsGraph.TeamsPresenceMonitor TeamsPresenceMonitor { get; init; }
    SimpleUsbDevice.SimpleUsbDevice UsbLightDevice { get; init; }

    class Settings
    {
        public Dictionary<MsGraph.AvailabilityStatus, SimpleUsbDevice.NormalizedDeviceSettings> DeviceSettings { get; set; } = new();
        public string TeamsTenantId { get; set; } = "";
        public string TeamsClientId { get; set; } = "";
        public string ComPort { get; set; } = "";
    }
    Settings StoredSettings { get; set; } = new();
    string SettingsFilePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDomain.CurrentDomain.FriendlyName, "Settings.json");
    string DefaultSettingsFilePath => System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "defaults.json");

    MsGraph.AvailabilityStatus SelectedAvailabilityStatus { get; set; } = MsGraph.AvailabilityStatus.Unknown;

    public MainWindow()
    {
        InitializeComponent();

        // Load settings file
        bool loadedSettings = false;
        if (System.IO.File.Exists(SettingsFilePath))
        {
            try
            {
                string jsonText = System.IO.File.ReadAllText(SettingsFilePath);
                StoredSettings = System.Text.Json.JsonSerializer.Deserialize<Settings>(jsonText) ?? StoredSettings;
                loadedSettings = true;
            }
            catch (Exception)
            {
                // Ignore errors reading settings
            }
        }
        
        if (!loadedSettings)
        {
            // Load default values
            try
            {
                string jsonText = System.IO.File.ReadAllText(DefaultSettingsFilePath);
                var defaulsSettings = System.Text.Json.JsonSerializer.Deserialize<Settings>(jsonText);
                if (defaulsSettings != null)
                {
                    StoredSettings.DeviceSettings = defaulsSettings.DeviceSettings;
                    StoredSettingsChanged(sendCommand: false);
                }
            }
            catch (Exception)
            {
                // Ignore errors reading defaults
            }
        }

        // Get random com port if not set
        if (StoredSettings.ComPort == string.Empty)
        {
            var lastport = SimpleUsbDevice.SimpleUsbDevice.GetPortNames().LastOrDefault();
            if (lastport != null)
            {
                StoredSettings.ComPort = lastport;
                StoredSettingsChanged(sendCommand: false);
            }
        }

        if (StoredSettings.TeamsClientId == string.Empty || StoredSettings.TeamsTenantId == string.Empty)
        {
            // Get teams client and tenant from user secrets, if available
            IConfigurationRoot config = new ConfigurationBuilder().AddUserSecrets<MainWindow>().Build();
            StoredSettings.TeamsClientId = config["Teams:ClientId"] ?? StoredSettings.TeamsClientId;
            StoredSettings.TeamsTenantId = config["Teams:TenantId"] ?? StoredSettings.TeamsTenantId;
            StoredSettingsChanged(sendCommand: false);
        }

        //
        // Device control
        //

        UsbLightDevice = new SimpleUsbDevice.SimpleUsbDevice(StoredSettings.ComPort);

        //
        // Teams presence monitor
        //

        TeamsPresenceMonitor = new MsGraph.TeamsPresenceMonitor(StoredSettings.TeamsClientId, StoredSettings.TeamsTenantId, WinRT.Interop.WindowNative.GetWindowHandle(this));
		TeamsPresenceMonitor.OnChange += TeamsPresenceMonitor_OnChange;

        //
        // UI
        //

        ColorPickerControl.ColorChanged += ColorPickerControl_ColorChanged;
        ServoSlider.ValueChanged += ServoSlider_ValueChanged;

        ColorPickerControl.IsEnabled = false;
        AvailabilityDropdown.IsEnabled = false;
        ServoSlider.IsEnabled = false;

        SetEditMode(ChangeSettingsSwitch.IsOn);
        ChangeSettingsSwitch.Toggled += (_, _) => SetEditMode(ChangeSettingsSwitch.IsOn);

        var availabilitySelectionflyout = new MenuFlyout() { Placement = FlyoutPlacementMode.Bottom };
        AvailabilityDropdown.Flyout = availabilitySelectionflyout;
        foreach (var avail in Enum.GetValues<MsGraph.AvailabilityStatus>())
        {
            var item = new MenuFlyoutItem { Text = avail.ToString() };
            item.Click += (s, e) => SetSelectedAvailabilityStatus(avail);
            availabilitySelectionflyout.Items.Add(item);

            if (!StoredSettings.DeviceSettings.ContainsKey(avail)) { StoredSettings.DeviceSettings[avail] = new(); } // in case not found in the dafaults or settings file.
        }
        SetSelectedAvailabilityStatus(MsGraph.AvailabilityStatus.Unknown);

        // Settings dialog
        SettingsButton.Click += async (s,_)=>
        {
            ContentDialog dialog = new ContentDialog();

            // XamlRoot must be set in the case of a ContentDialog running in a Desktop app
            dialog.XamlRoot = (s as Button)!.XamlRoot;
            dialog.Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style;
            dialog.Title = "Settings";
            dialog.PrimaryButtonText = "OK";
            dialog.DefaultButton = ContentDialogButton.Primary;
          
            var textBoxClientId = new TextBox() { Header = "Teams Client Id:", Text = StoredSettings.TeamsClientId };
            var textBoxTenantId = new TextBox() { Header = "Teams Tenant Id:", Text = StoredSettings.TeamsTenantId };

            var comportHeader = new TextBlock() { Text = "Com Port:" };
            var comportDropdown = new DropDownButton() { Content = StoredSettings.ComPort };

            var comPortSelectionflyout = new MenuFlyout() { Placement = FlyoutPlacementMode.Bottom };
            comportDropdown.Flyout = comPortSelectionflyout;
            foreach (string portName in SimpleUsbDevice.SimpleUsbDevice.GetPortNames())
            {
                var item = new MenuFlyoutItem { Text = portName };
                item.Click += (_, _) =>
                {
                    StoredSettings.ComPort = portName;
                    comportDropdown.Content = StoredSettings.ComPort;
                };
                comPortSelectionflyout.Items.Add(item);
            }

            var autoStartSwitch = new ToggleSwitch() { Header = "Auto start with Windows:" };
            try
            {
                StartupTask startupTask = await StartupTask.GetAsync(AppInfo.Current.DisplayInfo.DisplayName);
                autoStartSwitch.IsOn = startupTask.State == StartupTaskState.Enabled;
            }
            catch (Exception)
            {
                autoStartSwitch.IsOn = false; // Default to off if there's an error
            }

            var stackpanel = new StackPanel();
            stackpanel.Children.Add(textBoxClientId);
            stackpanel.Children.Add(textBoxTenantId);
            stackpanel.Children.Add(comportHeader);
            stackpanel.Children.Add(comportDropdown);
            stackpanel.Children.Add(autoStartSwitch);
            dialog.Content = new Page() { Content = stackpanel };
            
            await dialog.ShowAsync();

            StoredSettings.TeamsClientId = textBoxClientId.Text;
            StoredSettings.TeamsTenantId = textBoxTenantId.Text;
            TeamsPresenceMonitor.SetId(StoredSettings.TeamsClientId, StoredSettings.TeamsTenantId);
            UsbLightDevice.SetComPort(StoredSettings.ComPort);
            StoredSettingsChanged();

            await SetStartWithWindows(autoStartSwitch.IsOn);
        };

        Activated += (_, _) => 
        {
            // Start presence monitoring
            _ = Task.Run(async () => await TeamsPresenceMonitor.Run(Cts.Token));
        };

        Closed += (_, _) => Cts.Cancel();
    }

    private void SetEditMode(bool v)
    {
        AvailabilityDropdown.IsEnabled = v;
        ColorPickerControl.IsEnabled = v;
        ServoSlider.IsEnabled = v;
    }

    private void SetSelectedAvailabilityStatus(MsGraph.AvailabilityStatus status)
    {
        SelectedAvailabilityStatus = status;
        AvailabilityDropdown.Content = status.ToString();

        ColorPickerControl.Color = Windows.UI.Color.FromArgb(255,
            (byte)(StoredSettings.DeviceSettings[status].Red * 255.0),
            (byte)(StoredSettings.DeviceSettings[status].Green * 255.0),
            (byte)(StoredSettings.DeviceSettings[status].Blue * 255.0));
        ServoSlider.Value = StoredSettings.DeviceSettings[status].Servo * 100.0;
    }

    private void StoredSettingsChanged(bool sendCommand = true)
    {
        if (sendCommand)
        {
            UsbLightDevice.SendCommand(StoredSettings.DeviceSettings[SelectedAvailabilityStatus]);
        }

        var dir = System.IO.Path.GetDirectoryName(SettingsFilePath);
        if (dir != null && !System.IO.Directory.Exists(dir))
        {
            System.IO.Directory.CreateDirectory(dir);
        }

        string jsonText = System.Text.Json.JsonSerializer.Serialize(StoredSettings);
        System.IO.File.WriteAllText(SettingsFilePath, jsonText);
    }

	private void TeamsPresenceMonitor_OnChange(MsGraph.Availability obj)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            string txt = $"{obj.activity} - {obj.availability}";
            StatusText.Text = txt;

            if (!ChangeSettingsSwitch.IsOn)
            {
                SetSelectedAvailabilityStatus(obj.availability);
                UsbLightDevice.SendCommand(StoredSettings.DeviceSettings[SelectedAvailabilityStatus]);
            }
        });
    }

    private void ColorPickerControl_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (sender is ColorPicker colorPicker)
        {
            var color = colorPicker.Color;
            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;

            StoredSettings.DeviceSettings[SelectedAvailabilityStatus] = StoredSettings.DeviceSettings[SelectedAvailabilityStatus] with { Red = r, Green = g, Blue = b };
            StoredSettingsChanged();
        }
    }

    private void ServoSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is Slider slider)
        {
            double x = slider.Value / 100.0;

            StoredSettings.DeviceSettings[SelectedAvailabilityStatus] = StoredSettings.DeviceSettings[SelectedAvailabilityStatus] with { Servo = x };
            StoredSettingsChanged();
        }
    }

    async Task SetStartWithWindows(bool doStartWithWindows)
    {              
        try
        {
            StartupTask startupTask = await StartupTask.GetAsync(AppInfo.Current.DisplayInfo.DisplayName);
            if (doStartWithWindows)
            {
                if (startupTask.State == StartupTaskState.Disabled)
                {
                    await startupTask.RequestEnableAsync();
                }
            }
            else if (startupTask.State == StartupTaskState.Enabled)
            {
                startupTask.Disable();
            }
        }
        catch (Exception)
        {
            // Do nothing
        }
    }
}
