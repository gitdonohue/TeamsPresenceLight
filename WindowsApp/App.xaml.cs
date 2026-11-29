//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using System;

namespace PresenceLightApp;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var currentInstance = AppInstance.GetCurrent();
        var mainInstance = AppInstance.FindOrRegisterForKey("TeamsPresenceLight-MainInstance");
        if (!mainInstance.IsCurrent)
        {
            await mainInstance.RedirectActivationToAsync(currentInstance.GetActivatedEventArgs());
            Exit();
            return;
        }

        mainInstance.Activated += OnMainInstanceActivated;

        var launchedByStartupTask = currentInstance.GetActivatedEventArgs().Kind == ExtendedActivationKind.StartupTask;
        var startHidden = launchedByStartupTask || MainWindow.ReadStartMinimizedToTray();

        _window = new MainWindow(startHidden);
        if (!startHidden)
        {
            _window.ShowWindow();
        }
    }

    private void OnMainInstanceActivated(object? sender, AppActivationArguments e)
    {
        _window?.DispatcherQueue.TryEnqueue(() => _window?.ShowWindow());
    }
}
