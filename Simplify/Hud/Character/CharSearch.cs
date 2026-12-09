using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Character;

/// <summary>Suchfeld in der Kopfzeile und Trefferprüfung (Name, Kategorie).</summary>
public sealed class CharSearch
{
    public string Text = "";

    public bool Active => Text.Trim().Length > 0;

    public float Draw(string id, float x, float right, float mid, float s)
    {
        var w = MathF.Min(240f * s, right - x);
        if (w < 80f * s) return x;
        var fh = ImGui.GetFrameHeight();
        ImGui.SetCursorScreenPos(new Vector2(right - w, mid - fh / 2f));
        ImGui.SetNextItemWidth(w);
        SharedUi.Widgets.InputHint("##search" + id, Loc.T("Suchen …"), ref Text, 64);
        return right;
    }

    public bool Match(Item it)
    {
        var q = Text.Trim();
        if (q.Length == 0) return true;
        if (it.Name.ExtractText().Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        return it.ItemUICategory.IsValid && it.ItemUICategory.Value.Name.ExtractText().Contains(q, StringComparison.OrdinalIgnoreCase);
    }
}
