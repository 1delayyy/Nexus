using System.IO;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

/// <summary>A social button on the launcher page: brand logo image when available, glyph fallback.</summary>
public class SocialItemViewModel : ViewModelBase
{
    public SocialItemViewModel(SocialLink link, ConfigService config)
    {
        Name = link.Name;
        Url = link.Url;
        FallbackIcon = link.Icon;
        var resolved = config.ResolveAssetPath(link.IconPath);
        ImagePath = resolved is not null && File.Exists(resolved) ? resolved : null;
    }

    public string Name { get; }
    public string Url { get; }
    public string FallbackIcon { get; }
    public string? ImagePath { get; }
    public bool HasImage => ImagePath is not null;
}
