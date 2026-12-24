using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Update;

namespace InputPilot.Services;

public enum UpdateStep { None, Checking, Downloading, Ready, Current, NoAccess, Rejected, Failed, NotSupported }

/// <param name="RolledBack">The version that was installed but did not start, so the previous one was put back.</param>
public sealed record UpdateStatus(UpdateStep Step, Version? Version = null, Version? RolledBack = null);

/// <summary>Looks for new versions in the background and says when a good moment to install has come.</summary>
public sealed class Updater
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1), Interval = TimeSpan.FromHours(12), RetryAfter = TimeSpan.FromHours(1);
    private const uint IdleMs = 5 * 60_000;
    private readonly ConfigStore _config;
    private readonly Action _install;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly HttpClient _http = UpdateClient.CreateHttp();

    /// <param name="install">Called while the PC is idle and a checked update is waiting.</param>
    public Updater(ConfigStore config, Action install)
    {
        (_config, _install) = (config, install);
        Status = new(UpdateClient.PublicKey is null ? UpdateStep.NotSupported : UpdateStep.None, RolledBack: UpdateInstall.FailedVersion);
        _ = Task.Run(RunAsync);
    }

    public event Action? Changed;
    public UpdateStatus Status { get; private set; }
    private static Version Installed { get; } = Short(typeof(App).Assembly.GetName().Version!);

    private async Task RunAsync()
    {
        await Task.Delay(FirstCheck); // also leaves the installer time to finish, its folder is removed next
        await _busy.WaitAsync();
        try { if (Status.Step != UpdateStep.Ready) UpdateInstall.CleanUp(); }
        finally { _busy.Release(); }
        long next = 0;
        while (true)
        {
            if (_config.Current.AutoUpdate && UpdateClient.PublicKey is not null)
            {
                if (Status.Step != UpdateStep.Ready && Environment.TickCount64 >= next)
                {
                    await CheckAsync();
                    bool worked = Status.Step is UpdateStep.Ready or UpdateStep.Current;
                    next = Environment.TickCount64 + (long)(worked ? Interval : RetryAfter).TotalMilliseconds;
                }
                // A version that did not start is only tried again when the user asks for it.
                if (Status is { Step: UpdateStep.Ready } ready && ready.Version != UpdateInstall.FailedVersion && Idle() >= IdleMs) _install();
            }
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
    }

    public async Task CheckAsync()
    {
        if (UpdateClient.PublicKey is not { } key || !await _busy.WaitAsync(0)) return;
        try
        {
            if (Status.Step == UpdateStep.Ready) return;
            Set(new(UpdateStep.Checking));
            var client = new UpdateClient(_http, UpdateClient.Feed, key, UpdateClient.GitHubCliToken);
            var version = await client.DownloadAsync(Installed, UpdateInstall.Staging, v => Set(new(UpdateStep.Downloading, v)));
            Set(version is null ? new(UpdateStep.Current) : new(UpdateStep.Ready, version));
        }
        catch (Exception e)
        {
            Log.Write("Update", e);
            Set(new(e switch
            {
                UpdateAccessException => UpdateStep.NoAccess,
                InvalidDataException => UpdateStep.Rejected,
                _ => UpdateStep.Failed,
            }));
        }
        finally { _busy.Release(); }
    }

    /// <summary>Starts the downloaded version as its own installer. False when it could not be started.</summary>
    public bool Launch(bool minimized)
    {
        if (Status.Step != UpdateStep.Ready) return false;
        try
        {
            UpdateInstall.Launch(minimized);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            Log.Write("Update", e);
            Set(new(UpdateStep.Failed));
            return false;
        }
    }

    private void Set(UpdateStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }

    public static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private static uint Idle()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) : 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}
