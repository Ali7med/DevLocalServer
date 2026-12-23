namespace DevServer.Core.Configuration;

/// <summary>How often databases are backed up by themselves (CR-66).</summary>
public enum BackupSchedule
{
    Daily = 0,

    Weekly = 1,

    Off = 2,
}
