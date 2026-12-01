namespace ZapretControl.Native.Models;

public sealed record GameFilterState(string Mode, string TcpRange, string UdpRange);
public sealed record IpsetFilterState(string Mode, int EntriesCount, bool HasBackup, int BackupEntriesCount);
public sealed record FakeBinItem(string FileName, long SizeBytes, string Sha256)
{
    public override string ToString() => FileName;
}
public sealed record ActiveFakesState(string? DiscordCurrent, string? GameCurrent, IReadOnlyList<FakeBinItem> AvailableBins);
