namespace ZapretControl.Native.Models;

public sealed record UserProfile(
    string Id,
    string Name,
    string Description,
    bool IsDefault,
    string Strategy,
    string GameFilterMode,
    string GameFilterTcp,
    string GameFilterUdp,
    string IpsetMode,
    string? DiscordFakeBin,
    string? GameFakeBin)
{
    public override string ToString() => Name;
}
