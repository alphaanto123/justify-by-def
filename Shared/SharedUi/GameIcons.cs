using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace SharedUi;

/// <summary>
/// Sicheres Laden von Spielsymbolen (DESIGN.md, Regel ICON). <c>ITextureProvider.GetFromGameIcon</c> wirft
/// <c>IconNotFoundException</c>, wenn ein Symbol in den Spieldaten fehlt (Absturz in Simplify 0.1.154).
/// <see cref="Wrap"/> ersetzt <c>GetFromGameIcon(lookup).GetWrapOrEmpty()</c> und wirft nie:
/// HQ-Symbol fehlt → NQ-Symbol, Symbol fehlt ganz → leere, durchsichtige Textur.
/// </summary>
public static class GameIcons
{
    private static IDalamudTextureWrap? empty;

    public static IDalamudTextureWrap Wrap(ITextureProvider tp, in GameIconLookup lookup)
    {
        if (lookup.IconId != 0)
        {
            if (tp.TryGetFromGameIcon(lookup, out var tex)) return tex.GetWrapOrEmpty();
            if (lookup.ItemHq && tp.TryGetFromGameIcon(new GameIconLookup(lookup.IconId, false, lookup.HiRes, lookup.Language), out tex))
                return tex.GetWrapOrEmpty();
        }
        return Empty(tp);
    }

    /// <summary>true, wenn das Symbol existiert (z. B. um Platzhalter statt leerer Fläche zu zeichnen).</summary>
    public static bool Exists(ITextureProvider tp, in GameIconLookup lookup)
        => lookup.IconId != 0 && tp.TryGetIconPath(lookup, out _);

    private static IDalamudTextureWrap Empty(ITextureProvider tp)
        => empty ??= tp.CreateEmpty(RawImageSpecification.Rgba32(1, 1), false, false, "SharedUi.GameIcons.Empty");
}
