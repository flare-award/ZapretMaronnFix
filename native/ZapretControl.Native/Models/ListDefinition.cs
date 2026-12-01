namespace ZapretControl.Native.Models;

public sealed record ListDefinition(string Id, string Title, string RelativePath, string Group)
{
    public string FileName => Path.GetFileName(RelativePath);
    public override string ToString() => Title;
}
