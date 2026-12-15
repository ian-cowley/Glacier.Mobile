// <copyright file="IThermalMonitor.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;

namespace Glacier.Mobile.Edge;

/// <summary>
/// Device thermal pressure state mapped from iOS <c>NSProcessInfo.thermalState</c>
/// and Android <c>PowerManager.getCurrentThermalStatus()</c>.
/// </summary>
public enum EdgeThermalState : byte
{
    Nominal = 0,
    Fair = 1,
    Serious = 2,
    Critical = 3
}

/// <summary>
/// Contract for monitoring device thermal pressure to throttle edge inference threads dynamically.
/// </summary>
public interface IThermalMonitor : IDisposable
{
    EdgeThermalState CurrentState { get; }
    event Action<EdgeThermalState>? ThermalStateChanged;
}

/// <summary>
/// Controllable thermal monitor for portable runtimes and deterministic thermal-throttling tests.
/// </summary>
public sealed class ManualThermalMonitor : IThermalMonitor
{
    private EdgeThermalState _state;
    private bool _disposed;

    public EdgeThermalState CurrentState => _state;
    public event Action<EdgeThermalState>? ThermalStateChanged;

    public ManualThermalMonitor(EdgeThermalState initialState = EdgeThermalState.Nominal)
    {
        _state = initialState;
    }

    public void SetThermalState(EdgeThermalState state)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_state == state) return;
        _state = state;
        ThermalStateChanged?.Invoke(state);
    }

    public void Dispose()
    {
        _disposed = true;
    }
}

#if ANDROID
/// <summary>
/// Android thermal status bridge reading <c>PowerManager.CurrentThermalStatus</c> via NDK/Android APIs.
/// </summary>
public sealed class AndroidThermalMonitor : IThermalMonitor
{
    public EdgeThermalState CurrentState
    {
        get
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(29))
                return EdgeThermalState.Nominal;

            var pm = Android.App.Application.Context.GetSystemService(Android.Content.Context.PowerService) as Android.OS.PowerManager;
            if (pm == null) return EdgeThermalState.Nominal;

            return pm.CurrentThermalStatus switch
            {
                Android.OS.ThermalStatus.None or Android.OS.ThermalStatus.Light => EdgeThermalState.Nominal,
                Android.OS.ThermalStatus.Moderate => EdgeThermalState.Fair,
                Android.OS.ThermalStatus.Severe => EdgeThermalState.Serious,
                _ => EdgeThermalState.Critical
            };
        }
    }

    public event Action<EdgeThermalState>? ThermalStateChanged
    {
        add { }
        remove { }
    }

    public void Dispose() { }
}
#endif

#if IOS || MACCATALYST
/// <summary>
/// Apple thermal state monitor observing <c>NSProcessInfo.ProcessInfo.ThermalState</c>.
/// </summary>
public sealed class IosThermalMonitor : IThermalMonitor
{
    private Foundation.NSObject? _observer;

    public EdgeThermalState CurrentState => MapState(Foundation.NSProcessInfo.ProcessInfo.ThermalState);
    public event Action<EdgeThermalState>? ThermalStateChanged;

    public IosThermalMonitor()
    {
        _observer = Foundation.NSNotificationCenter.DefaultCenter.AddObserver(
            Foundation.NSProcessInfo.ThermalStateDidChangeNotification,
            _ => ThermalStateChanged?.Invoke(CurrentState));
    }

    private static EdgeThermalState MapState(Foundation.NSProcessInfoThermalState state) => state switch
    {
        Foundation.NSProcessInfoThermalState.Nominal => EdgeThermalState.Nominal,
        Foundation.NSProcessInfoThermalState.Fair => EdgeThermalState.Fair,
        Foundation.NSProcessInfoThermalState.Serious => EdgeThermalState.Serious,
        _ => EdgeThermalState.Critical
    };

    public void Dispose()
    {
        if (_observer != null)
        {
            Foundation.NSNotificationCenter.DefaultCenter.RemoveObserver(_observer);
            _observer.Dispose();
            _observer = null;
        }
    }
}
#endif
