namespace ZapretControl.Native.Models;

public sealed record StrategyItem(string FileName, string DisplayName, string FullPath)
{
    public override string ToString() => DisplayName;
}
