namespace ZapretControl.Native.Models;

public sealed class AppSettings
{
    public string ZapretDir { get; set; } = "";
    public string SelectedStrategy { get; set; } = "general (ALT11).bat";
    public string ActiveProfileId { get; set; } = "default";
    public bool AutoStartStrategyOnLaunch { get; set; }
    public bool LaunchOnWindowsStartup { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool ShowWinwsConsole { get; set; }
    public bool AutoRestartOnFilterChange { get; set; } = true;
    public string Theme { get; set; } = "dark";
    public string Density { get; set; } = "standard";
    public string Accent { get; set; } = "blue";
    public string PacketEngine { get; set; } = "winws2";
    public int HostsBackupLimit { get; set; } = 5;
    public bool EventLogEnabled { get; set; } = true;
    public int EventLogLimit { get; set; } = 200;
    public int TestHistoryLimit { get; set; } = 20;
}
