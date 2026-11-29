//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

using Microsoft.Extensions.Configuration;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using PresenceLightApp.Services;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace PresenceLightApp;

public sealed partial class MainWindow : WinUIEx.WindowEx
{
    readonly CancellationTokenSource Cts = new();
    readonly TrayIconService _trayIcon;
    bool isMonitoring;
    bool isShuttingDown;
    MsGraph.TeamsPresenceMonitor TeamsPresenceMonitor { get; init; }
    SimpleUsbDevice.SimpleUsbDevice UsbLightDevice { get; init; }

    class Settings
    {
        public Dictionary<MsGraph.AvailabilityStatus, SimpleUsbDevice.NormalizedDeviceSettings> DeviceSettings { get; set; } = new();
        public string TeamsTenantId { get; set; } = "";
        public string TeamsClientId { get; set; } = "";
        public string ComPort { get; set; } = "";
        public bool StartMinimizedToTray { get; set; } = false;
        public bool MinimizeToTrayOnClose { get; set; } = true;
    }
    Settings StoredSettings { get; set; } = new();
    static string SettingsFilePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDomain.CurrentDomain.FriendlyName, "Settings.json");
    string DefaultSettingsFilePath => System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "defaults.json");

    MsGraph.AvailabilityStatus SelectedAvailabilityStatus { get; set; } = MsGraph.AvailabilityStatus.Unknown;

    internal static bool ReadStartMinimizedToTray()
    {
        if (!System.IO.File.Exists(SettingsFilePath))
        {
            return false;
        }

        try
        {
            string jsonText = System.IO.File.ReadAllText(SettingsFilePath);
            var settings = System.Text.Json.JsonSerializer.Deserialize<Settings>(jsonText);
            return settings?.StartMinimizedToTray == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public MainWindow(bool startHidden = false)
    {
        InitializeComponent();

        var appIconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (System.IO.File.Exists(appIconPath))
        {
            AppWindow.SetIcon(appIconPath);
        }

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

            var startMinimizedSwitch = new ToggleSwitch()
            {
                Header = "Start minimized to tray:",
                IsOn = StoredSettings.StartMinimizedToTray
            };
            var minimizeOnCloseSwitch = new ToggleSwitch()
            {
                Header = "Minimize to tray on close:",
                IsOn = StoredSettings.MinimizeToTrayOnClose
            };

            var startupStatus = await StartupTaskService.GetStatusAsync();
            var autoStartSwitch = new ToggleSwitch()
            {
                Header = "Launch at Windows sign-in:",
                IsOn = startupStatus.IsEnabled,
                IsEnabled = startupStatus.IsSupported
            };

            var stackpanel = new StackPanel() { Spacing = 8 };
            stackpanel.Children.Add(textBoxClientId);
            stackpanel.Children.Add(textBoxTenantId);
            stackpanel.Children.Add(comportHeader);
            stackpanel.Children.Add(comportDropdown);
            stackpanel.Children.Add(startMinimizedSwitch);
            stackpanel.Children.Add(minimizeOnCloseSwitch);
            stackpanel.Children.Add(autoStartSwitch);
            if (!startupStatus.IsSupported && !string.IsNullOrWhiteSpace(startupStatus.StatusNote))
            {
                stackpanel.Children.Add(new TextBlock()
                {
                    Text = startupStatus.StatusNote,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.7
                });
            }
            dialog.Content = new Page() { Content = stackpanel };

            await dialog.ShowAsync();

            StoredSettings.TeamsClientId = textBoxClientId.Text;
            StoredSettings.TeamsTenantId = textBoxTenantId.Text;
            StoredSettings.StartMinimizedToTray = startMinimizedSwitch.IsOn;
            StoredSettings.MinimizeToTrayOnClose = minimizeOnCloseSwitch.IsOn;
            TeamsPresenceMonitor.SetId(StoredSettings.TeamsClientId, StoredSettings.TeamsTenantId);
            UsbLightDevice.SetComPort(StoredSettings.ComPort);
            StoredSettingsChanged();

            if (startupStatus.IsSupported && autoStartSwitch.IsOn != startupStatus.IsEnabled)
            {
                await StartupTaskService.SetEnabledAsync(autoStartSwitch.IsOn);
            }
        };

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += (_, _) => DispatcherQueue.TryEnqueue(ShowWindow);
        _trayIcon.ExitRequested += (_, _) => DispatcherQueue.TryEnqueue(ExitApplication);

        AppWindow.Closing += (_, args) =>
        {
            if (!isShuttingDown && StoredSettings.MinimizeToTrayOnClose)
            {
                args.Cancel = true;
                HideToTray();
                return;
            }

            if (!isShuttingDown)
            {
                args.Cancel = true;
                ExitApplication();
            }
        };

        StartMonitoring();

        if (startHidden)
        {
            HideToTray();
        }
    }

    internal void StartMonitoring()
    {
        if (isMonitoring)
        {
            return;
        }

        isMonitoring = true;
        _ = Task.Run(async () => await TeamsPresenceMonitor.Run(Cts.Token));
    }

    public void ShowWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        AppWindow.Show();
        Activate();
    }

    internal void HideToTray()
    {
        AppWindow.Hide();
    }

    private void ExitApplication()
    {
        if (isShuttingDown)
        {
            return;
        }

        isShuttingDown = true;
        try
        {
            Cts.Cancel();
            UsbLightDevice.Dispose();
        }
        finally
        {
            _trayIcon.Dispose();
            Close();
            Application.Current.Exit();
        }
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
			_trayIcon.UpdateTooltip($"Teams Presence Light — {txt}");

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
}
