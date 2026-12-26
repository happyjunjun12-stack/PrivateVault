using System.Reflection;

namespace PrivateVault;

internal static class AppBrand
{
    internal static Icon? Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PrivateVault.Brand.ico");
        if (stream is null) return null;
        using var icon = new Icon(stream, new Size(64, 64));
        return (Icon)icon.Clone();
    }
}
