using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Cards;

/// <summary>
/// DIE Vorschaukarte für Statuseffekte (Statusbereiche am Kombi-Element, Zielinfo, Fokus, Gruppenliste …):
/// Symbol, Name, Art, Restdauer, Stufe und Beschreibung aus dem Spiel.
/// </summary>
public static class StatusCard
{
    /// <param name="statusId">Zeile im Blatt Status (0 = nur Name, z. B. Beispieldaten im Editor)</param>
    /// <param name="icon">Symbol wie angezeigt (bei Stapeln schon die Stufe)</param>
    public static void Tooltip(uint statusId, uint icon, string name, float remaining, int stacks, float scale = 1f)
    {
        var p = Theme.P;
        using (Card.Tooltip(scale))
        {
            var s = Card.Px(scale);
            var sub = "";
            var desc = "";
            var tags = new List<string>();
            if (statusId != 0 && Plugin.DataManager.GetExcelSheet<Status>().TryGetRow(statusId, out var row))
            {
                if (name.Length == 0) name = row.Name.ExtractText();
                sub = row.StatusCategory switch
                {
                    1 => Loc.T("Stärkender Effekt"),
                    2 => Loc.T("Schwächender Effekt"),
                    _ => Loc.T("Effekt"),
                };
                if (row.MaxStacks > 1 && stacks > 0) tags.Add(string.Format(Loc.T("Stufe {0}/{1}"), stacks, row.MaxStacks));
                if (row.CanDispel) tags.Add(Loc.T("Entfernbar"));
                if (row.IsPermanent) tags.Add(Loc.T("Dauerhaft"));
                desc = Menus.MenuExec.Text(row.Description);
            }

            var col = sub == Loc.T("Schwächender Effekt") ? new Vector4(1f, 0.6f, 0.5f, 1f) : p.Text;
            Card.Header(icon, name, col, sub, remaining > 0.05f ? FormatTime(remaining) : null, s, 32f * s);
            Card.Tags(tags, s);
            Card.Description(desc, s);
        }
    }

    public static string FormatTime(float seconds)
    {
        if (seconds >= 3600f) return $"{(int)MathF.Ceiling(seconds / 3600f)} h";
        if (seconds >= 60f) return $"{(int)MathF.Ceiling(seconds / 60f)} min";
        return $"{(int)MathF.Ceiling(seconds)} s";
    }
}
