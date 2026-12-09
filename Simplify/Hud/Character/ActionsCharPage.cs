using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Simplify.Hud.Menus;

namespace Simplify.Hud.Character;

/// <summary>
/// Kommandoliste als Reiter im Sammelfenster „Charakter &amp; Besitz“ (nach Arsenal). Nur im Sammelfenster:
/// der Inhalt ist die Seite aus den Spielmenüs (<see cref="ActionsPage"/>); ihr eigenes Fenster bleibt dort. Ist der Reiter
/// im Sammelfenster aktiv, öffnet das Original der Kommandoliste dieses Sammelfenster (siehe MenusUi.Target).
/// </summary>
public sealed class ActionsCharPage : CharPage
{
    public const string PageId = "actions";
    public override string Id => PageId;
    public override string Label => "Kommandoliste";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Fire;
    public override Vector2 DefaultSize => new(760f, 560f);
    public override Vector2 MinSize => new(420f, 320f);
    public override string Info => "Kommandoliste aus den Spielmenüs als Reiter im Sammelfenster";
    public override string[] Commands => System.Array.Empty<string>();
    public override bool BundleOnly => true;

    /// <summary>Die Seite aus den Spielmenüs (dort angelegt).</summary>
    public static MenuPage? Menu => MenusUi.Windows.FirstOrDefault(w => w.Page is ActionsPage)?.Page;

    public override void Draw(float s, bool editor, float scale)
    {
        var m = Menu;
        if (m == null) return;
        m.Draw(ImGui.GetContentRegionAvail(), s, editor);
    }

    public override IEnumerable<PanelGroup> Groups() => Menu?.PanelGroups() ?? Enumerable.Empty<PanelGroup>();
}
