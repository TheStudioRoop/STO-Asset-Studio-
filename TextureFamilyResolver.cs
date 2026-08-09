using System.IO;
using System.Text.RegularExpressions;

namespace STOAzerothStudio;

public sealed record TextureFamilyMatch(
    string BaseName,
    TextureReference? Diffuse,
    TextureReference? Normal,
    TextureReference? Glow,
    TextureReference? Specular,
    int Score,
    bool NamedInMset)
{
    public int ChannelCount =>
        new[] { Diffuse, Normal, Glow, Specular }.Count(texture => texture is not null);

    public bool CanApply => Diffuse is not null;

    public string ChannelSummary
    {
        get
        {
            var channels = new List<string>();
            if (Diffuse is not null)
                channels.Add("diffuse");
            if (Normal is not null)
                channels.Add("normal");
            if (Glow is not null)
                channels.Add("glow");
            if (Specular is not null)
                channels.Add("specular");

            return channels.Count == 0
                ? "no indexed image channels"
                : string.Join(", ", channels);
        }
    }
}

public static partial class TextureFamilyResolver
{
    public static TextureFamilyMatch? FindBest(
        MsetParseResult mset,
        IReadOnlyList<TextureReference> suggestions)
    {
        if (suggestions.Count == 0)
            return null;

        return suggestions
            .Select(texture => new
            {
                Texture = texture,
                Channel = GetChannel(texture) ??
                    (IsDeclaredFamily(mset, texture.Name)
                        ? TextureChannel.Diffuse
                        : null),
                BaseName = GetFamilyBaseName(texture.Name)
            })
            .Where(item => item.Channel is not null && !string.IsNullOrWhiteSpace(item.BaseName))
            .GroupBy(item => item.BaseName, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                bool namedInMset = IsDeclaredFamily(mset, group.Key);
                TextureReference? Pick(TextureChannel channel) => group
                    .Where(item => item.Channel == channel)
                    .OrderByDescending(item => FormatPriority(item.Texture.FullPath))
                    .ThenByDescending(item => item.Texture.Score)
                    .Select(item => item.Texture)
                    .FirstOrDefault();

                TextureReference? diffuse = Pick(TextureChannel.Diffuse);
                TextureReference? normal = Pick(TextureChannel.Normal);
                TextureReference? glow = Pick(TextureChannel.Glow);
                TextureReference? specular = Pick(TextureChannel.Specular);
                int channelCount = new[] { diffuse, normal, glow, specular }
                    .Count(texture => texture is not null);
                // Keep resolver relevance dominant. A weak but complete family
                // must not outrank a stronger model-specific family.
                int score = group.Max(item => item.Texture.Score) + channelCount * 5;

                if (namedInMset)
                    score += 10000;
                if (diffuse is not null)
                    score += 100;

                return new TextureFamilyMatch(
                    group.Key,
                    diffuse,
                    normal,
                    glow,
                    specular,
                    score,
                    namedInMset);
            })
            .Where(family => family.Diffuse is not null)
            .OrderByDescending(family => family.Score)
            .ThenByDescending(family => family.ChannelCount)
            .ThenBy(family => family.BaseName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public static IReadOnlyList<TextureFamilyMatch> FindDeclared(
        MsetParseResult mset,
        IReadOnlyList<TextureReference> entries)
    {
        return mset.MaterialFamilies
            .Select(GetFamilyBaseName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(familyName =>
            {
                var matching = entries
                    .Select(texture => new
                    {
                        Texture = texture,
                        Channel = GetChannel(texture),
                        BaseName = GetFamilyBaseName(texture.Name)
                    })
                    .Where(item =>
                        item.Channel is not null &&
                        item.BaseName.Equals(
                            familyName,
                            StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                TextureReference? Pick(TextureChannel channel) => matching
                    .Where(item => item.Channel == channel)
                    .OrderByDescending(item => FormatPriority(item.Texture.FullPath))
                    .ThenByDescending(item => item.Texture.Score)
                    .Select(item => item.Texture)
                    .FirstOrDefault();

                TextureReference? diffuse = Pick(TextureChannel.Diffuse);
                TextureReference? normal = Pick(TextureChannel.Normal);
                TextureReference? glow = Pick(TextureChannel.Glow);
                TextureReference? specular = Pick(TextureChannel.Specular);

                return new TextureFamilyMatch(
                    familyName,
                    diffuse,
                    normal,
                    glow,
                    specular,
                    matching.Select(item => item.Texture.Score).DefaultIfEmpty().Max(),
                    true);
            })
            .ToArray();
    }

    private static bool IsDeclaredFamily(MsetParseResult mset, string candidateName)
    {
        string candidateBase = GetFamilyBaseName(candidateName);
        return mset.MaterialFamilies.Any(declared =>
            GetFamilyBaseName(declared).Equals(
                candidateBase,
                StringComparison.OrdinalIgnoreCase));
    }

    private static TextureChannel? GetChannel(TextureReference texture)
    {
        string suffix = ChannelSuffixRegex().Match(texture.Name).Groups["channel"].Value;
        if (!string.IsNullOrWhiteSpace(suffix))
        {
            return suffix.ToLowerInvariant() switch
            {
                "d" or "diff" or "diffuse" => TextureChannel.Diffuse,
                "n" or "nx" or "norm" or "normal" => TextureChannel.Normal,
                "l" or "g" or "glow" or "lumi" or "e" or "emissive" => TextureChannel.Glow,
                "s" or "spec" or "specular" => TextureChannel.Specular,
                _ => null
            };
        }

        return texture.TextureType.ToLowerInvariant() switch
        {
            "diffuse" => TextureChannel.Diffuse,
            "normal" => TextureChannel.Normal,
            "glow" => TextureChannel.Glow,
            "specular" => TextureChannel.Specular,
            _ => null
        };
    }

    public static string GetFamilyBaseName(string name)
    {
        Match match = ChannelSuffixRegex().Match(name);
        return match.Success ? name[..match.Index] : name;
    }

    private static int FormatPriority(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wtex" => 5,
            ".png" => 4,
            ".jpg" or ".jpeg" => 3,
            ".dds" or ".tga" => 2,
            ".htex" => 1,
            _ => 0
        };

    [GeneratedRegex(
        "_(?<channel>d|diff|diffuse|n|nx|norm|normal|s|spec|specular|l|g|glow|lumi|e|emissive)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChannelSuffixRegex();

    private enum TextureChannel
    {
        Diffuse,
        Normal,
        Glow,
        Specular
    }
}
