using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;

namespace Simplify.Hud.Game.Chat;

/// <summary>Kanalgruppen des Chats (Filter der Reiter, Farben). Mehrere Spielkanäle bilden eine Gruppe (z. B. LS1–8).</summary>
public enum ChatGroup
{
    Say,
    Shout,
    Yell,
    Tell,
    Party,
    Alliance,
    FreeCompany,
    Linkshell,
    CrossLinkshell,
    Novice,
    PvpTeam,
    Emote,
    Echo,
    System,
    Error,
    Progress,
    Npc,
    Battle,
}

/// <summary>Ein Reiter im Simplify-Chat: Name und welche Kanalgruppen er zeigt.</summary>
[Serializable]
public class ChatTab
{
    public string Name { get; set; } = "";
    public HashSet<ChatGroup> Groups { get; set; } = new();
}

/// <summary>Farbe einer Kanalgruppe (Palettenplatz oder eigene Farbe; beides leer = Standardfarbe des Kanals).</summary>
[Serializable]
public class ChatColor
{
    public string? Slot { get; set; }
    public Vector4 Color { get; set; }
}

/// <summary>Einstellungen des Simplify-Chats (ersetzt das Chatfenster des Spiels).</summary>
[Serializable]
public class ChatSettings : ElementSettings
{
    public float Width { get; set; } = 520f;
    /// <summary>Höhe des Verlaufs (ohne Reiter und Eingabe).</summary>
    public float Height { get; set; } = 220f;
    public float LineSpacing { get; set; } = 2f;
    public bool ShowTabs { get; set; } = true;
    public bool ShowInput { get; set; } = true;
    public bool ShowTime { get; set; } = true;
    /// <summary>Kurzes Kanalkürzel vor dem Namen (z. B. [FG], [LS1]).</summary>
    public bool ShowChannelTag { get; set; } = true;
    /// <summary>Nachrichten je Reiter im Speicher (älteste fallen heraus).</summary>
    public int MaxMessages { get; set; } = 1000;

    /// <summary>
    /// Die Eingabe übernimmt die Tastatur nur, wenn man sie ausdrücklich öffnet (Enter, „/“ oder Klick).
    /// Andere Tasten (auch nicht belegte) gehen immer ans Spiel, selbst wenn das Spiel sein Chat-Eingabefeld dafür öffnen würde.
    /// </summary>
    public bool StrictActivation { get; set; } = true;
    /// <summary>Nach dem Senden bleibt die Eingabe aktiv (wie in manchen Chat-Plugins); Standard aus = Tastatur geht zurück ans Spiel.</summary>
    public bool KeepInputAfterSend { get; set; }

    /// <summary>
    /// Nach Zeit ausblenden: ohne Aktivität blendet der Chat nach <see cref="FadeDelay"/> s weich aus
    /// (Motion), neue Nachricht, Maus darüber oder offene Eingabe blenden ihn weich wieder ein.
    /// </summary>
    public bool FadeWhenIdle { get; set; }
    public float FadeDelay { get; set; } = 20f;
    /// <summary>Deckkraft im ausgeblendeten Zustand (0 = ganz weg, Klicks gehen dann ans Spiel).</summary>
    public float FadeOpacity { get; set; }
    /// <summary>Dauer des Ausblendens bzw. Einblendens in Sekunden.</summary>
    public float FadeOutDuration { get; set; } = 0.8f;
    public float FadeInDuration { get; set; } = 0.25f;
    /// <summary>Beim Ausblenden ein Stück nach unten gleiten.</summary>
    public bool FadeSlide { get; set; } = true;
    /// <summary>Eingabezeile bleibt sichtbar, nur Reiter und Verlauf blenden aus.</summary>
    public bool FadeKeepInput { get; set; }
    public bool WakeOnMessage { get; set; } = true;
    public bool WakeOnHover { get; set; } = true;

    public List<ChatTab> Tabs { get; set; } = DefaultTabs();
    public int ActiveTab { get; set; }

    /// <summary>Eigene Kanalfarben (fehlt = Standard, ähnlich dem Spiel).</summary>
    public Dictionary<ChatGroup, ChatColor> Colors { get; set; } = new();

    public TextStyle TextMessage { get; set; } = new() { StyleSlot = FontPalette.Text };
    public TextStyle TextTime { get; set; } = new() { StyleSlot = FontPalette.Small };
    public TextStyle TextTabs { get; set; } = new() { StyleSlot = FontPalette.Label };

    public static List<ChatTab> DefaultTabs()
    {
        var all = new HashSet<ChatGroup>((ChatGroup[])Enum.GetValues(typeof(ChatGroup)));
        all.Remove(ChatGroup.Battle);
        return new List<ChatTab>
        {
            new() { Name = "Allgemein", Groups = all },
            new() { Name = "Gruppe", Groups = new() { ChatGroup.Party, ChatGroup.Alliance, ChatGroup.Tell } },
            new() { Name = "Gemeinschaft", Groups = new() { ChatGroup.FreeCompany, ChatGroup.Linkshell, ChatGroup.CrossLinkshell, ChatGroup.Novice, ChatGroup.Tell } },
            new() { Name = "Kampf", Groups = new() { ChatGroup.Battle } },
        };
    }

    public static Vector4 DefaultColor(ChatGroup g) => g switch
    {
        ChatGroup.Say => Theme.Rgb(247, 247, 247),
        ChatGroup.Shout => Theme.Rgb(255, 166, 102),
        ChatGroup.Yell => Theme.Rgb(255, 255, 0),
        ChatGroup.Tell => Theme.Rgb(255, 184, 222),
        ChatGroup.Party => Theme.Rgb(102, 229, 255),
        ChatGroup.Alliance => Theme.Rgb(255, 127, 0),
        ChatGroup.FreeCompany => Theme.Rgb(171, 219, 229),
        ChatGroup.Linkshell => Theme.Rgb(212, 255, 125),
        ChatGroup.CrossLinkshell => Theme.Rgb(212, 255, 125),
        ChatGroup.Novice => Theme.Rgb(212, 255, 125),
        ChatGroup.PvpTeam => Theme.Rgb(171, 219, 229),
        ChatGroup.Emote => Theme.Rgb(186, 255, 240),
        ChatGroup.Echo => Theme.Rgb(204, 204, 204),
        ChatGroup.Error => Theme.Rgb(255, 74, 74),
        ChatGroup.Progress => Theme.Rgb(255, 222, 115),
        ChatGroup.Npc => Theme.Rgb(171, 214, 255),
        ChatGroup.Battle => Theme.Rgb(220, 220, 220),
        _ => Theme.Rgb(204, 204, 204),
    };

    public Vector4 ColorOf(ChatGroup g)
    {
        if (Colors.TryGetValue(g, out var c))
        {
            if (!string.IsNullOrEmpty(c.Slot)) return ColorPalette.Resolve(c.Slot, DefaultColor(g));
            if (c.Color.W > 0) return c.Color;
        }

        return DefaultColor(g);
    }
}
