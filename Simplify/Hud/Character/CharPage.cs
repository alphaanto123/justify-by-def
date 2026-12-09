using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using DalamudAgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Character;

/// <summary>
/// Inhalt eines Charakter-/Besitzfensters. Dieselbe Seite wird als eigenes Fenster (<see cref="PageWindow"/>) oder als Reiter
/// im Sammelfenster (<see cref="BundleWindow"/>) gezeichnet.
/// </summary>
public abstract class CharPage
{
    /// <summary>Kurz-Id („inventory“ …); Element-Id = simplify.char.&lt;Id&gt;.</summary>
    public abstract string Id { get; }
    /// <summary>Deutscher Name (Loc.T).</summary>
    public abstract string Label { get; }
    public abstract FontAwesomeIcon Icon { get; }
    public abstract Vector2 DefaultSize { get; }
    public virtual Vector2 MinSize => new(360f, 300f);
    /// <summary>Beschreibung für die Seite „Fenster“.</summary>
    public abstract string Info { get; }

    /// <summary>Englische Namen des Hauptmenü-Befehls (Blatt MainCommand).</summary>
    public abstract string[] Commands { get; }
    /// <summary>Agents/Addons des Originals, die umgeleitet werden (leer = nur über den Hauptmenü-Befehl).</summary>
    public virtual DalamudAgentId[] Agents => System.Array.Empty<DalamudAgentId>();
    public virtual string[] Addons => System.Array.Empty<string>();

    public string ElementId => "simplify.char." + Id;

    /// <summary>Nur als Reiter im Sammelfenster (kein eigenes Fenster, keine Umleitung).</summary>
    public virtual bool BundleOnly => false;

    /// <summary>Suche/Filter in der Kopfzeile (optional). Gibt das rechte Ende zurück.</summary>
    public virtual float DrawHeaderCenter(float x, float right, float mid, float s) => x;

    /// <summary>Inhalt zeichnen (im Kindfenster). <paramref name="scale"/> = Elementskalierung (für Schriften/Tooltips).</summary>
    public abstract void Draw(float s, bool editor, float scale);

    /// <summary>Eigene Panel-Gruppen dieser Seite.</summary>
    public virtual IEnumerable<PanelGroup> Groups() => Enumerable.Empty<PanelGroup>();

    /// <summary>Suchtext der Seite (Hauptmenü-Fenster setzen ihn für alle Seiten), leer = Seite hat keine Suche.</summary>
    public virtual string Query { get => ""; set { } }

    /// <summary>Treffer zum Suchtext, null = Seite kann nicht suchen.</summary>
    public virtual int? CountMatches() => null;

    protected static CharacterSettings C => Plugin.Configuration.Character;
}
