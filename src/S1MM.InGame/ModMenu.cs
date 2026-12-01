using System.Diagnostics;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.EventSystems;

[assembly: MelonInfo(typeof(S1MM.InGame.ModMenu), "S1MM In-Game Mod Manager", S1MM.InGame.BuildInfo.Version, "Qxnvcy")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonPlatformDomain(MelonPlatformDomainAttribute.CompatibleDomains.IL2CPP)]

namespace S1MM.InGame;

/// <summary>
/// Adds a "Mods" button to the Schedule I main menu that lists every mod in Mods/ and Plugins/
/// and lets you turn them on/off. Changes are file renames, so they apply after a restart.
/// </summary>
public sealed class ModMenu : MelonMod
{
    private const string MenuScene = "Menu";
    private const string SteamAppId = "3164500";

    private enum Filter { All, Running, Off, Changed }

    private MelonPreferences_Entry<string> _hotkey = null!;
    private MelonPreferences_Entry<bool> _menuOnly = null!;

    private readonly Dictionary<string, bool> _startupState = new();
    private readonly Dictionary<string, LoadedMelon> _knownNames = new();
    private List<ModEntry> _entries = new();
    private bool _inMenu;
    private bool _open;
    private Vector2 _scroll;
    private string? _message;
    private KeyCode _key = KeyCode.F8;
    private bool _keyHeld;                 // swallow OS key-repeat KeyDown events
    private EventSystem? _disabledEventSystem;

    // Cached so OnGUI (called several times per frame: Layout, Repaint, input) doesn't rebuild strings/LINQ every call.
    private Filter _filter = Filter.All;
    private int[] _visible = Array.Empty<int>();
    private readonly string[] _tabLabels = new string[4];
    private string[] _subLines = Array.Empty<string>();
    private bool _pending;
    private string _summary = "";

    // ---- look ------------------------------------------------------------------------------------
    private static readonly Color Overlay = new(0f, 0f, 0f, 0.66f);
    private static readonly Color PanelBg = Hex(0x0C110E);
    private static readonly Color PanelBorder = Hex(0x2C3D30);
    private static readonly Color RowBg = new(27f / 255f, 37f / 255f, 30f / 255f, 0.92f);   // artwork shows faintly through
    private static readonly Color RowHover = new(36f / 255f, 49f / 255f, 40f / 255f, 0.95f);
    private static readonly Color Line = Hex(0x2C3D30);
    private static readonly Color TabTrack = Hex(0x141C16);
    private static readonly Color TabHover = Hex(0x243128);
    private static readonly Color Selected = Hex(0x2C4A25);     // selected filter
    private static readonly Color SelectedHover = Hex(0x365A2D);
    private static readonly Color Accent = Hex(0x7BD15A);       // primary actions, ON switch (dark text on it)
    private static readonly Color AccentHover = Hex(0x96E576);
    private static readonly Color Neutral = Hex(0x1B251E);
    private static readonly Color NeutralHover = Hex(0x243128);
    private static readonly Color SwitchOff = Hex(0x2C3830);
    private static readonly Color Thumb = Hex(0x3A5240);
    private static readonly Color TextMain = Hex(0xECF2EC);
    private static readonly Color TextDim = Hex(0xCBD4CE);
    private static readonly Color OnAccent = Hex(0x0B1608);

    // Letter badges for mods without a picture: muted, distinct, all readable under white text.
    private static readonly Color[] BadgeColors =
    {
        Hex(0x2E7D4F), Hex(0x2F6690), Hex(0x7A4BA8), Hex(0xA8553A),
        Hex(0x8A7A2B), Hex(0x2B7F86), Hex(0xA0405F), Hex(0x55606B),
    };

    // Per-entry, rebuilt on Refresh (indexes match _entries).
    private string[] _initials = Array.Empty<string>();
    private Color[] _badgeColors = Array.Empty<Color>();
    private GUIStyle?[] _iconStyles = Array.Empty<GUIStyle?>();
    // Loaded pictures by file path; null = couldn't load. Kept across refreshes.
    private readonly Dictionary<string, GUIStyle?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ModStatus, float> _chipWidths = new();

    // Main-menu launcher card.
    private static readonly Color Leaf = Hex(0x7BD15A);          // leaf-green accent
    private static readonly Color CardBg = Hex(0x141C16);
    private static readonly Color CardBgHover = Hex(0x1B251E);
    private static readonly Color CardBorder = Hex(0x2C3D30);
    private static readonly Color TileBg = Hex(0x1A2A1F);
    private static readonly Color TileBgHover = Hex(0x21382A);
    private static readonly Color Glyph = Hex(0xD9E3DC);
    private static readonly Color Amber = Hex(0xFFC44D);
    private static readonly Color Shadow = new(0f, 0f, 0f, 0.38f);

    private Txt? _title, _subtitle, _name, _meta, _chip, _buttonText, _buttonTextDark, _tabText, _tabTextOn, _footer, _empty, _iconLetter;
    private Txt? _launchTitle, _launchSub, _launchWarn, _chevron;
    private GUIStyle? _hit;   // an invisible button: no background, no text
    private string _launchLine = "";
    private float _hoverT;
    private float _styleScale = -1;
    private float S => Mathf.Clamp(Screen.height / 1080f, 0.75f, 2.5f);

    private (string folder, string dir)[] Folders => new[]
    {
        ("Mods", MelonEnvironment.ModsDirectory),
        ("Plugins", MelonEnvironment.PluginsDirectory),
    };

    // ==============================================================================================
    // Lifecycle
    // ==============================================================================================

    public override void OnInitializeMelon()
    {
        var cat = MelonPreferences.CreateCategory("S1MM_InGame", "S1MM In-Game Mod Manager");
        _hotkey = cat.CreateEntry("Hotkey", "F8", description: "Key that opens/closes the mod list (Unity KeyCode name, e.g. F8, F10, Insert).");
        _menuOnly = cat.CreateEntry("MainMenuOnly", true, description: "Only show the mod list on the main menu. Set false to allow the hotkey in-game too.");
        // Enum.TryParse also accepts numbers ("0" = KeyCode.None, which would match every text-input KeyDown).
        if (!Enum.TryParse(_hotkey.Value, true, out _key) || _key == KeyCode.None || !Enum.IsDefined(_key)) _key = KeyCode.F8;

        // What's on disk now is what MelonLoader loaded this session.
        foreach (var (k, v) in ModCatalog.Snapshot(Folders)) _startupState[k] = v;
        LoggerInstance.Msg($"Ready. Open the mod list from the main menu or press {_key}.");
    }

    public override void OnLateInitializeMelon()
    {
        // All melons are registered by now; remember their names so mods disabled this session keep a nice label.
        var pluginsPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(MelonEnvironment.PluginsDirectory)).ToLowerInvariant() + Path.DirectorySeparatorChar;
        foreach (var (path, info) in LoadedMelonsByPath())
        {
            var folder = path.StartsWith(pluginsPrefix, StringComparison.Ordinal) ? "Plugins" : "Mods";
            _knownNames[ModCatalog.KeyFor(folder, Path.GetFileName(path))] = info;
        }
    }

    public override void OnSceneWasInitialized(int buildIndex, string sceneName)
    {
        _inMenu = sceneName == MenuScene;
        if (!_inMenu && _menuOnly.Value) { SetOpen(false); return; }
        if (_inMenu && !_open) Refresh();   // fills the launcher's "N running" line
        // Still open across a scene load (Menu reloaded, or hotkey allowed in-game): the EventSystem we paused
        // was destroyed with the old scene and the new scene's one is live, so re-apply the pause to it.
        if (_open) { ResumeEventSystem(); PauseEventSystem(); }
    }

    private static Dictionary<string, LoadedMelon> LoadedMelonsByPath()
    {
        var map = new Dictionary<string, LoadedMelon>();
        foreach (var m in MelonBase.RegisteredMelons)
        {
            var loc = m.MelonAssembly?.Location;
            if (string.IsNullOrEmpty(loc)) continue;
            map[Path.GetFullPath(loc).ToLowerInvariant()] = new LoadedMelon(m.Info.Name, m.Info.Version, m.Info.Author);
        }
        return map;
    }

    // ==============================================================================================
    // State
    // ==============================================================================================

    private void Refresh()
    {
        try
        {
            _entries = ModCatalog.Scan(Folders, LoadedMelonsByPath(), _startupState, _knownNames, MelonAssembly?.Location);
            _subLines = _entries.Select(SubLine).ToArray();
            _initials = _entries.Select(e => ModCatalog.Initials(e.DisplayName)).ToArray();
            _badgeColors = _entries.Select(e => BadgeColors[ModCatalog.ColorIndex(e.DisplayName, BadgeColors.Length)]).ToArray();
            _iconStyles = _entries.Select(e => e.IconPath == null ? null : IconStyle(e.IconPath)).ToArray();
        }
        catch (Exception e)
        {
            _message = "Couldn't read the Mods folder: " + e.Message;
            LoggerInstance.Error(e.ToString());
        }
        UpdateDerived();
    }

    private static string SubLine(ModEntry e)
    {
        var parts = new List<string>(4);
        if (e.IsSelf) parts.Add("v" + BuildInfo.Label);
        else if (!string.IsNullOrEmpty(e.Version)) parts.Add("v" + e.Version);
        if (!string.IsNullOrEmpty(e.Author)) parts.Add(e.Author!);
        parts.Add(e.Folder);
        if (e.IsSelf) parts.Add("this menu");
        return string.Join("  ·  ", parts);
    }

    private static bool Matches(ModEntry e, Filter f) => f switch
    {
        Filter.Running => e.Status == ModStatus.Running,
        Filter.Off => !e.EnabledOnDisk,
        Filter.Changed => e.PendingRestart,
        _ => true,
    };

    /// <summary>Recomputes filter results, tab counts and the footer summary after any change.</summary>
    private void UpdateDerived()
    {
        _visible = Enumerable.Range(0, _entries.Count).Where(i => Matches(_entries[i], _filter)).ToArray();
        _tabLabels[(int)Filter.All] = $"All  {_entries.Count}";
        _tabLabels[(int)Filter.Running] = $"Running  {_entries.Count(e => Matches(e, Filter.Running))}";
        _tabLabels[(int)Filter.Off] = $"Off  {_entries.Count(e => Matches(e, Filter.Off))}";
        _tabLabels[(int)Filter.Changed] = $"Changed  {_entries.Count(e => Matches(e, Filter.Changed))}";
        _pending = _entries.Any(e => e.PendingRestart);
        int running = _entries.Count(e => e.Status == ModStatus.Running);
        _summary = _pending
            ? "Restart the game to apply your changes."
            : $"{running} mod(s) running.";
        _launchLine = _pending
            ? $"Restart to apply  ·  {_key}"
            : $"{running} running  ·  {_key}";
    }

    private void SetFilter(Filter f)
    {
        if (_filter == f) return;
        _filter = f;
        _scroll = Vector2.zero;
        UpdateDerived();
    }

    private void SetOpen(bool open)
    {
        if (open == _open) return;
        _open = open;
        if (open) { _message = null; Refresh(); }   // clear first so a Refresh error message survives

        // IMGUI doesn't block clicks to the game's own menu, so pause its EventSystem while we're open.
        if (open) PauseEventSystem(); else ResumeEventSystem();
    }

    private void PauseEventSystem()
    {
        try
        {
            var es = EventSystem.current;
            if (es != null && es.enabled)
            {
                es.enabled = false;
                _disabledEventSystem = es;
            }
        }
        catch (Exception e) { LoggerInstance.Warning("Couldn't pause the menu EventSystem: " + e.Message); }
    }

    private void ResumeEventSystem()
    {
        try
        {
            // Unity's overloaded != is false for an EventSystem destroyed by a scene change.
            if (_disabledEventSystem != null) _disabledEventSystem.enabled = true;
        }
        catch (Exception e) { LoggerInstance.Warning("Couldn't resume the menu EventSystem: " + e.Message); }
        _disabledEventSystem = null;
    }

    // ==============================================================================================
    // GUI
    // ==============================================================================================

    public override void OnGUI()
    {
        bool allowed = _inMenu || !_menuOnly.Value;
        if (!allowed) { _keyHeld = false; return; }   // we won't see the KeyUp out here; don't eat the next press

        var ev = Event.current;
        if (ev != null)
        {
            if (ev.keyCode == _key)
            {
                var type = ev.type;
                if (type == EventType.KeyDown)
                {
                    // Holding the key sends repeated KeyDown events; only toggle on the first one.
                    if (!_keyHeld) SetOpen(!_open);
                    _keyHeld = true;
                    ev.Use();
                }
                else if (type == EventType.KeyUp)
                {
                    _keyHeld = false;
                }
            }
            else if (_open && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                SetOpen(false);
                ev.Use();
            }
        }

        EnsureStyles();
        if (!_open)
        {
            if (_inMenu) DrawModsButton();
            return;
        }
        DrawWindow();
    }

    /// <summary>
    /// Main-menu launcher: a dark rounded card on the right edge with a leaf-green accent, a module icon,
    /// "MODS" plus a live status line, and a chevron. Hover eases it out from the edge and lights the border.
    /// </summary>
    private void DrawModsButton()
    {
        float s = S;
        var ev = Event.current;

        float w = 252 * s, h = 66 * s;
        float baseX = Screen.width - w - 28 * s, y = (Screen.height - h) / 2f;
        // Hit-test against the resting rect so the card sliding under the cursor can't flicker the hover.
        var hit = new Rect(baseX - 8 * s, y, w + 8 * s, h);
        bool hover = ev != null && hit.Contains(ev.mousePosition);
        if (ev != null && ev.type == EventType.Repaint)
            _hoverT = Approach(_hoverT, hover ? 1f : 0f, Time.unscaledDeltaTime * 9f);
        float t = Smooth(_hoverT);

        var r = R(baseX - 6 * s * t, y, w, h);
        float rad = 12 * s;

        // Card: soft drop shadow, border, body.
        Round(R(r.x + 2 * s, r.y + 4 * s, r.width, r.height), Shadow, rad);
        Round(r, Lerp(CardBorder, Leaf, t * 0.85f), rad);
        Round(Inset(r, 1), Lerp(CardBg, CardBgHover, t), rad - 1);

        // Accent bar along the left edge.
        float barH = Mathf.Round(h * (0.46f + 0.18f * t));
        Round(R(r.x + 1, r.y + (h - barH) / 2f, 3 * s, barH), Leaf, 1.5f * s);

        DrawArt("art-leaf.png", R(r.xMax - 92 * s, r.y + 4 * s, h - 8 * s, h - 8 * s), 0.16f + 0.1f * t);

        float tile = Mathf.Round(38 * s);
        var tr = R(r.x + 16 * s, r.y + (h - tile) / 2f, tile, tile);
        DrawLogo(tr, t);

        float tx = tr.xMax + 14 * s, tw = r.xMax - tx - 34 * s;
        Text(R(tx, r.y + 10 * s, tw, 26 * s), "MODS", _launchTitle);
        Text(R(tx, r.y + 36 * s, tw, 22 * s), _launchLine, _pending ? _launchWarn : _launchSub);

        // Chevron nudges right on hover.
        var prev = GUI.color;
        GUI.color = Lerp(TextDim, Leaf, t);
        Text(R(r.xMax - 32 * s + 3 * s * t, r.y, 22 * s, h), "›", _chevron);
        GUI.color = prev;

        if (GUI.Button(hit, "", _hit!)) SetOpen(true);
    }

    // The mod menu's own icon (three switches on purple), embedded in this DLL. Loaded once; mipmapped so it stays
    // smooth when drawn much smaller than 128px.
    private static Texture2D? _logoTex;
    private static GUIStyle? _logo;
    private bool _logoFailed;

    private void EnsureLogo()
    {
        if (_logoFailed || (_logo != null && _logoTex != null)) return;
        try
        {
            using var stream = typeof(ModMenu).Assembly.GetManifestResourceStream("s1mm.png")
                               ?? throw new InvalidOperationException("icon resource missing");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (!ImageConversion.LoadImage(tex, bytes.ToArray(), false)) throw new InvalidOperationException("not a readable image");
            _logoTex = tex;
            _logo = TextureStyle(tex, 0);
        }
        catch (Exception e)
        {
            _logoFailed = true;
            LoggerInstance.Warning("Couldn't load the S1MM icon, using the plain one: " + e.Message);
        }
    }

    // ---- theme artwork (the mod manager's plants and weapons, embedded as PNGs) ---------------------
    private static readonly string[] TabArt = { "art-leaf.png", "art-pistol.png", "art-knife.png", "art-bat.png" };
    private static readonly Dictionary<string, (Texture2D? tex, GUIStyle? style)> _art = new();

    private GUIStyle? Art(string name)
    {
        if (_art.TryGetValue(name, out var cached) && (cached.style == null || cached.tex != null)) return cached.style;
        Texture2D? tex = null;
        GUIStyle? style = null;
        try
        {
            using var stream = typeof(ModMenu).Assembly.GetManifestResourceStream(name)
                               ?? throw new InvalidOperationException("artwork resource missing");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (!ImageConversion.LoadImage(tex, bytes.ToArray(), false)) throw new InvalidOperationException("not a readable image");
            style = TextureStyle(tex, 0);
        }
        catch (Exception e) { LoggerInstance.Warning($"Couldn't load artwork {name}: {e.Message}"); }
        _art[name] = (tex, style); // a failure is remembered, so it's only tried and logged once
        return style;
    }

    private void DrawArt(string name, Rect r, float opacity)
    {
        var style = Art(name);
        if (style == null) return;
        var prev = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, opacity);
        GUI.Box(r, _noContent, style);
        GUI.color = prev;
    }

    /// <summary>Potted plants standing on <paramref name="floor"/>, as many as fit between the two x positions.</summary>
    private void DrawPlantShelf(float from, float to, float floor)
    {
        float s = S, x = from;
        float[] sizes = { 46, 66, 54, 70, 50, 62 };
        foreach (var size in sizes)
        {
            float d = Mathf.Round(size * s), step = d * 0.72f; // canvases overlap: the pots are narrower than the leaves
            if (x + d > to) return;
            DrawArt("art-plant.png", R(x, floor - d + 1, d, d), 0.6f);
            x += step;
        }
    }

    // Header background: deep green into a purple grow-light glow, with the window's rounded top corners.
    private static Texture2D? _bandTex;
    private static GUIStyle? _band;
    private static (int w, int h, int r) _bandSize;

    private void DrawHeaderBand(Rect r, float radius)
    {
        var size = (Mathf.RoundToInt(r.width), Mathf.RoundToInt(r.height), Mathf.RoundToInt(radius));
        if (_band == null || _bandTex == null || _bandSize != size)
        {
            if (_bandTex != null) UnityEngine.Object.Destroy(_bandTex);
            var (w, h, rad) = size;
            Color green = Hex(0x17261A), purple = Hex(0x2A1E3E), end = Hex(0x141C16);
            var px = new Color32[w * h];
            for (int x = 0; x < w; x++)
            {
                float u = x / Mathf.Max(1f, w - 1f);
                Color column = u < 0.55f ? Lerp(green, purple, u / 0.55f) : Lerp(purple, end, (u - 0.55f) / 0.45f);
                for (int y = 0; y < h; y++)
                {
                    // Texture row 0 is the bottom, so only the highest rows get rounded corners.
                    float cx = Mathf.Max(0, Mathf.Max(rad - (x + 0.5f), (x + 0.5f) - (w - rad)));
                    float cy = Mathf.Max(0, (y + 0.5f) - (h - rad));
                    var c = column;
                    c.a = cx > 0 && cy > 0 ? Mathf.Clamp01(rad - Mathf.Sqrt(cx * cx + cy * cy) + 0.5f) : 1f;
                    px[y * w + x] = c;
                }
            }
            _bandTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            _bandTex.SetPixels32(px);
            _bandTex.Apply(false, true);
            _band = TextureStyle(_bandTex, 0);
            _bandSize = size;
        }
        GUI.Box(r, _noContent, _band);
    }

    /// <summary>The S1MM icon; if it couldn't be loaded, the 2x2 "modules" glyph instead.</summary>
    private void DrawLogo(Rect tr, float t)
    {
        if (_logo != null)
        {
            GUI.Box(tr, _noContent, _logo);
            return;
        }
        DrawModulesGlyph(tr, t);
    }

    /// <summary>Rounded tile with a 2x2 "modules" glyph, one block lit in leaf green.</summary>
    private void DrawModulesGlyph(Rect tr, float t)
    {
        float s = S;
        Round(tr, Lerp(TileBg, TileBgHover, t), 9 * s);
        float b = Mathf.Round(tr.width * 0.24f), g = Mathf.Round(3 * s);
        float gx = tr.x + Mathf.Round((tr.width - b * 2 - g) / 2f), gy = tr.y + Mathf.Round((tr.height - b * 2 - g) / 2f);
        float br = 2.5f * s;
        Round(new Rect(gx, gy, b, b), Leaf, br);
        Round(new Rect(gx + b + g, gy, b, b), Glyph, br);
        Round(new Rect(gx, gy + b + g, b, b), Glyph, br);
        Round(new Rect(gx + b + g, gy + b + g, b, b), Glyph, br);
    }

    private void DrawWindow()
    {
        float s = S;
        var ev = Event.current;
        Fill(new Rect(0, 0, Screen.width, Screen.height), Overlay);

        float w = Mathf.Min(880 * s, Screen.width - 40 * s);
        float h = Mathf.Min(680 * s, Screen.height - 60 * s);
        var win = R((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        float rad = 18 * s;
        Round(R(win.x, win.y + 10 * s, win.width, win.height), Shadow, rad);
        Round(win, PanelBorder, rad);
        Round(Inset(win, 1), PanelBg, rad - 1);

        // ---- header ----
        float pad = Mathf.Round(24 * s);
        float headerH = Mathf.Round(90 * s);
        var band = new Rect(win.x + 1, win.y + 1, win.width - 2, headerH);
        DrawHeaderBand(band, rad - 1);
        Fill(new Rect(band.x, band.yMax, band.width, Mathf.Max(1, Mathf.Round(2 * s))), Accent);
        float tile = Mathf.Round(42 * s);
        var tr = R(win.x + pad, win.y + pad, tile, tile);
        DrawLogo(tr, 0f);
        float tx = tr.xMax + 14 * s;
        Text(R(tx, tr.y - 5 * s, 300 * s, 32 * s), "Mods", _title);
        float titleW = Measure("Mods", _title!);
        Text(R(tx + titleW + 10 * s, tr.y - 1 * s, 260 * s, 28 * s), "v" + BuildInfo.Label, _meta);
        Text(R(tx, tr.y + 26 * s, win.xMax - tx - 140 * s, 24 * s), "Turn mods on or off. Changes apply after you restart the game.", _subtitle);
        float cw = 92 * s, ch = 36 * s;
        DrawPlantShelf(tx + Measure("Turn mods on or off. Changes apply after you restart the game.", _subtitle!) + 20 * s,
            win.xMax - pad - cw - 14 * s, band.yMax);
        if (FilledButton(R(win.xMax - pad - cw, tr.y + (tile - ch) / 2f, cw, ch), "Close", Neutral, NeutralHover, _buttonText!))
        {
            SetOpen(false);
            return;
        }

        // ---- filter tabs: one rounded track with a pill for the selected filter ----
        float segPad = Mathf.Round(4 * s), tabH = Mathf.Round(34 * s), tabW = Mathf.Round(128 * s);
        var track = R(win.x + pad, band.yMax + 14 * s, tabW * 4 + segPad * 2, tabH + segPad * 2);
        Round(track, TabTrack, track.height / 2f);
        for (int i = 0; i < 4; i++)
        {
            var f = (Filter)i;
            bool selected = _filter == f;
            var seg = new Rect(track.x + segPad + i * tabW, track.y + segPad, tabW, tabH);
            bool hov = ev != null && seg.Contains(ev.mousePosition);
            if (selected) Round(seg, hov ? SelectedHover : Selected, tabH / 2f);
            else if (hov) Round(seg, TabHover, tabH / 2f);
            // Icon and label centred together; the whole segment is the button.
            var style = selected ? _tabTextOn! : _tabText!;
            float icon = Mathf.Round(20 * s), space = Mathf.Round(7 * s);
            float labelW = Measure(_tabLabels[i], style);
            float left = seg.x + (seg.width - icon - space - labelW) / 2f;
            DrawArt(TabArt[i], R(left, seg.y + (seg.height - icon) / 2f, icon, icon), selected || hov ? 1f : 0.75f);
            Text(R(left + icon + space, seg.y, labelW + 2, seg.height), _tabLabels[i], style);
            if (GUI.Button(seg, "", _hit!)) SetFilter(f);
        }

        // ---- list: rounded cards with gaps, slim rounded scrollbar ----
        float footerH = Mathf.Round(76 * s);
        float listTop = Mathf.Round(track.yMax + 16 * s);
        var view = new Rect(win.x + pad, listTop, win.width - pad * 2, win.yMax - footerH - listTop);
        float rowH = Mathf.Round(66 * s), rowGap = Mathf.Round(8 * s), step = rowH + rowGap;
        float sbW = Mathf.Round(6 * s), sbGap = Mathf.Round(10 * s);
        float contentH = Mathf.Max(0, _visible.Length * step - rowGap);
        bool overflow = contentH > view.height;
        var content = new Rect(0, 0, overflow ? view.width - sbW - sbGap : view.width, Mathf.Max(view.height, contentH));
        // Rows partly scrolled out are clipped visually but their local rects can still contain the mouse when it's
        // over the tabs/footer; only let rows react while the mouse is really over the list.
        bool mouseInList = ev != null && view.Contains(ev.mousePosition);
        float crest = Mathf.Min(250 * s, view.height);
        DrawArt("art-crest.png", R(view.xMax - crest - 10 * s, view.yMax - crest, crest, crest), 0.17f);
        _scroll.y = Mathf.Round(_scroll.y);
        _scroll = BeginSlimScrollView(view, _scroll, content, sbW, sbGap);
        if (_visible.Length == 0)
        {
            Text(new Rect(0, 0, content.width, rowH * 2), _filter == Filter.Changed ? "No changes yet." : "No mods here.", _empty);
        }
        var mouse = Event.current?.mousePosition ?? Vector2.zero;
        for (int vi = 0; vi < _visible.Length; vi++)
        {
            float ry = vi * step;
            // Only draw rows that are on screen.
            if (ry + rowH < _scroll.y || ry > _scroll.y + view.height) continue;
            int i = _visible[vi];
            if (i >= _entries.Count) continue;
            DrawRow(_entries[i], i, new Rect(0, ry, content.width, rowH), mouse, mouseInList);
        }
        GUI.EndScrollView();

        // ---- footer ----
        float fy = win.yMax - footerH;
        Fill(new Rect(win.x + pad, fy, win.width - pad * 2, 1), Line);
        float bh = Mathf.Round(38 * s);
        float by = fy + (footerH - bh) / 2f;
        float bx = win.xMax - pad;
        float gap = Mathf.Round(8 * s);

        if (_pending)
        {
            float qw = 96 * s;
            bx -= qw;
            if (FilledButton(R(bx, by, qw, bh), "Quit", Neutral, NeutralHover, _buttonText!)) Application.Quit();
            bx -= gap;
            float rw = 160 * s;
            bx -= rw;
            if (FilledButton(R(bx, by, rw, bh), "Restart game", Accent, AccentHover, _buttonTextDark!)) RestartGame();
            bx -= gap;
        }
        float fw = 150 * s;
        bx -= fw;
        if (FilledButton(R(bx, by, fw, bh), "Open folder", Neutral, NeutralHover, _buttonText!)) OpenFolder(MelonEnvironment.ModsDirectory);
        bx -= gap;
        float rfw = 110 * s;
        bx -= rfw;
        if (FilledButton(R(bx, by, rfw, bh), "Refresh", Neutral, NeutralHover, _buttonText!)) { _message = null; Refresh(); }

        Text(R(win.x + pad, fy, Mathf.Max(0, bx - win.x - pad * 2), footerH), _message ?? _summary, _footer);
    }

    private void DrawRow(ModEntry e, int index, Rect r, Vector2 mouse, bool mouseInList)
    {
        float s = S;
        bool hover = mouseInList && r.Contains(mouse);
        Round(r, hover ? RowHover : RowBg, 12 * s);

        // Icon: the mod's own picture, else a coloured letter badge. Dimmed while the mod is off.
        float ic = Mathf.Round(42 * s);
        var ir = R(r.x + 12 * s, r.y + (r.height - ic) / 2f, ic, ic);
        var prev = GUI.color;
        if (!e.EnabledOnDisk) GUI.color = new Color(1f, 1f, 1f, 0.45f);
        var pic = index < _iconStyles.Length ? _iconStyles[index] : null;
        if (pic == null && e.IsSelf) pic = _logo;
        if (pic != null) GUI.Box(ir, _noContent, pic);
        else
        {
            Round(ir, index < _badgeColors.Length ? _badgeColors[index] : Neutral, 10 * s);
            Text(ir, index < _initials.Length ? _initials[index] : "?", _iconLetter);
        }
        GUI.color = prev;

        // Right side: status chip, then the switch.
        float switchW = Mathf.Round(54 * s), switchH = Mathf.Round(30 * s);
        float chipH = Mathf.Round(26 * s);
        float chipW = _chipWidths.TryGetValue(e.Status, out var cwv) ? cwv : 120 * s;
        var sw = R(r.xMax - 14 * s - switchW, r.y + (r.height - switchH) / 2f, switchW, switchH);
        var chip = R(sw.x - 14 * s - chipW, r.y + (r.height - chipH) / 2f, chipW, chipH);

        float textX = ir.xMax + 14 * s;
        float textW = Mathf.Max(0, chip.x - 12 * s - textX);
        Text(R(textX, r.y + 9 * s, textW, 26 * s), e.DisplayName, _name);
        Text(R(textX, r.y + 36 * s, textW, 22 * s), index < _subLines.Length ? _subLines[index] : e.Folder, _meta);

        var sc = StatusColor(e.Status);
        Round(chip, new Color(sc.r, sc.g, sc.b, 0.15f), chipH / 2f);
        GUI.color = sc;
        Text(chip, StatusText(e.Status), _chip);
        GUI.color = prev;

        // Pill switch with a round knob.
        bool on = e.EnabledOnDisk;
        bool swHover = mouseInList && sw.Contains(mouse);
        Round(sw, on ? (swHover ? AccentHover : Accent) : (swHover ? PanelBorder : SwitchOff), switchH / 2f);
        float inset = Mathf.Round(3 * s), knob = switchH - inset * 2;
        Round(new Rect(on ? sw.xMax - inset - knob : sw.x + inset, sw.y + inset, knob, knob), on ? Color.white : TextDim, knob / 2f);
        // Not a Button while the mouse is outside the list: a clipped switch must not swallow the MouseDown
        // meant for a footer/tab button.
        if (mouseInList && GUI.Button(sw, "", _hit!)) Toggle(e, !on);
    }

    // ---- drawing helpers -------------------------------------------------------------------------

    /// <summary>Pixel-aligned rect. Half-pixel positions make IMGUI text look blurry.</summary>
    private static Rect R(float x, float y, float w, float h) =>
        new(Mathf.Round(x), Mathf.Round(y), Mathf.Round(w), Mathf.Round(h));

    private static Rect Inset(Rect r, float d) => new(r.x + d, r.y + d, r.width - d * 2, r.height - d * 2);

    // GUI.DrawTexture is unusable here: every overload ends in the 12-arg one, whose Il2CppInterop body throws
    // "Method unstripping failed". Instead draw a GUI.Box (native) with a style whose background is a white
    // texture; GUI.color tints it like DrawTexture would.
    private static Texture2D? _white;
    private static GUIStyle? _fill;
    private static GUIContent? _noContent;

    private static void Fill(Rect r, Color c)
    {
        // Called on every event (not only Repaint) so the Box's control ID keeps later buttons' IDs stable.
        if (_fill == null) return;
        var prev = GUI.color;
        GUI.color = c;
        GUI.Box(r, _noContent, _fill);
        GUI.color = prev;
    }

    private static void EnsureFill()
    {
        if (_fill != null && _white != null) return;   // Unity == : also rebuilds if the texture got destroyed
        _white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        _white.SetPixel(0, 0, Color.white);
        _white.Apply();
        _noContent = new GUIContent();
        _fill = TextureStyle(_white, 0);
    }

    private static GUIStyle TextureStyle(Texture2D tex, int border)
    {
        var st = new GUIStyle
        {
            border = new RectOffset(border, border, border, border),
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
        };
        // Every state gets the texture: IMGUI falls back to normal only when a state has no background.
        st.normal.background = tex;
        st.hover.background = tex;
        st.active.background = tex;
        st.focused.background = tex;
        return st;
    }

    // Rounded fills: one small anti-aliased rounded-square texture per radius, 9-sliced by the GUIStyle border
    // so corners keep their radius at any size.
    private static readonly Dictionary<int, (Texture2D tex, GUIStyle style)> _rounds = new();

    private static void Round(Rect r, Color c, float radius)
    {
        int rad = Mathf.Min(Mathf.RoundToInt(radius), Mathf.FloorToInt(Mathf.Min(r.width, r.height) / 2f));
        if (rad < 2) { Fill(r, c); return; }
        var prev = GUI.color;
        GUI.color = c;
        GUI.Box(r, _noContent, RoundStyle(rad));
        GUI.color = prev;
    }

    private static GUIStyle RoundStyle(int radius)
    {
        if (_rounds.TryGetValue(radius, out var cached) && cached.tex != null) return cached.style;
        var tex = RoundedTexture(radius * 2 + 2, radius * 2 + 2, radius, null);
        var style = TextureStyle(tex, radius);
        _rounds[radius] = (tex, style);
        return style;
    }

    /// <summary>White rounded rectangle (or, with <paramref name="source"/>, that picture with rounded corners).</summary>
    private static Texture2D RoundedTexture(int w, int h, float radius, Color32[]? source)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, source != null)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = source != null ? FilterMode.Trilinear : FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            // Distance into the nearest corner's quarter circle (0 along the straight edges and inside).
            float cx = Mathf.Max(0, Mathf.Max(radius - (x + 0.5f), (x + 0.5f) - (w - radius)));
            float cy = Mathf.Max(0, Mathf.Max(radius - (y + 0.5f), (y + 0.5f) - (h - radius)));
            float a = Mathf.Clamp01(radius - Mathf.Sqrt(cx * cx + cy * cy) + 0.5f);
            int i = y * w + x;
            var c = source != null ? source[i] : new Color32(255, 255, 255, 255);
            c.a = (byte)(c.a * a);
            px[i] = c;
        }
        tex.SetPixels32(px);
        tex.Apply(source != null, true);
        return tex;
    }

    /// <summary>
    /// A mod's own picture as a GUIStyle background, mipmapped so it stays smooth when drawn small.
    /// Cached by path; null when the file can't be read as an image.
    /// </summary>
    private GUIStyle? IconStyle(string path)
    {
        if (_iconCache.TryGetValue(path, out var cached)) return cached;
        GUIStyle? style = null;
        try
        {
            if (new FileInfo(path).Length <= 8 * 1024 * 1024)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false)) style = TextureStyle(tex, 0);
                else UnityEngine.Object.Destroy(tex);
            }
        }
        catch (Exception e) { LoggerInstance.Warning($"Couldn't load icon {path}: {e.Message}"); }
        _iconCache[path] = style;
        return style;
    }

    /// <summary>
    /// BeginScrollView with a slim rounded thumb and no track. The skin's scrollbar styles are swapped only
    /// for this call (that's when IMGUI draws the bar) and put back so other mods' windows look unchanged.
    /// </summary>
    private Vector2 BeginSlimScrollView(Rect view, Vector2 scroll, Rect content, float width, float gap)
    {
        var bar = GUI.skin.verticalScrollbar;
        var thumb = GUI.skin.verticalScrollbarThumb;
        var bg = bar.normal.background;
        var barW = bar.fixedWidth;
        var barMargin = bar.margin;
        var barPadding = bar.padding;
        var tN = thumb.normal.background; var tH = thumb.hover.background; var tA = thumb.active.background;
        var tW = thumb.fixedWidth;
        var tBorder = thumb.border;
        var prev = GUI.color;
        try
        {
            int rad = Mathf.Max(2, Mathf.RoundToInt(width / 2f));
            var tex = RoundStyle(rad).normal.background;
            bar.normal.background = null;
            bar.fixedWidth = width;
            bar.margin = new RectOffset(Mathf.RoundToInt(gap), 0, 0, 0);
            bar.padding = new RectOffset(0, 0, 0, 0);
            thumb.normal.background = tex; thumb.hover.background = tex; thumb.active.background = tex;
            thumb.fixedWidth = width;
            thumb.border = new RectOffset(rad, rad, rad, rad);
            GUI.color = Thumb;
            return GUI.BeginScrollView(view, scroll, content);
        }
        finally
        {
            GUI.color = prev;
            bar.normal.background = bg;
            bar.fixedWidth = barW;
            bar.margin = barMargin;
            bar.padding = barPadding;
            thumb.normal.background = tN; thumb.hover.background = tH; thumb.active.background = tA;
            thumb.fixedWidth = tW;
            thumb.border = tBorder;
        }
    }

    private static Color Lerp(Color a, Color b, float t) =>
        new(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);

    private static float Approach(float v, float target, float step) =>
        v < target ? Mathf.Min(v + step, target) : Mathf.Max(v - step, target);

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    // ---- crisp text ------------------------------------------------------------------------------
    // Each line is drawn once by Windows (see CrispText) and shown as a texture, pixel for pixel.

    private sealed record Txt(int Px, bool Bold, Color Color, TextAnchor Anchor, GUIStyle Fallback);

    private static readonly Dictionary<(string text, int px, bool bold, int max), (Texture2D tex, GUIStyle style, int w, int h)> _textCache = new();
    private static readonly Dictionary<(string text, int px, bool bold), int> _widths = new();
    private bool _crispFailed;

    private static void ClearTextCache()
    {
        foreach (var entry in _textCache.Values)
            if (entry.tex != null) UnityEngine.Object.Destroy(entry.tex);
        _textCache.Clear();
        _widths.Clear();
    }

    private float Measure(string text, Txt t)
    {
        if (!_crispFailed)
        {
            try
            {
                if (!_widths.TryGetValue((text, t.Px, t.Bold), out var w))
                    _widths[(text, t.Px, t.Bold)] = w = CrispText.Measure(text, t.Px, t.Bold).width;
                return w;
            }
            catch (Exception e) { CrispFailed(e); }
        }
        return t.Fallback.CalcSize(new GUIContent(text)).x;
    }

    private void Text(Rect r, string text, Txt? t)
    {
        if (t == null || string.IsNullOrEmpty(text)) return;
        if (!_crispFailed)
        {
            try
            {
                var key = (text, t.Px, t.Bold, Mathf.FloorToInt(r.width));
                if (!_textCache.TryGetValue(key, out var img) || img.tex == null)
                {
                    if (_textCache.Count > 400) ClearTextCache();
                    _textCache[key] = img = MakeText(CrispText.Fit(text, t.Px, t.Bold, key.Item4), t);
                }
                int textW = img.w - CrispText.Pad * 2;
                float x = t.Anchor is TextAnchor.MiddleCenter ? r.x + Mathf.Floor((r.width - textW) / 2f)
                    : t.Anchor is TextAnchor.MiddleRight ? r.xMax - textW
                    : r.x;
                float y = r.y + Mathf.Floor((r.height - img.h) / 2f);
                var prev = GUI.color;
                GUI.color = new Color(prev.r * t.Color.r, prev.g * t.Color.g, prev.b * t.Color.b, prev.a * t.Color.a);
                GUI.Box(new Rect(Mathf.Round(x) - CrispText.Pad, Mathf.Round(y), img.w, img.h), _noContent, img.style);
                GUI.color = prev;
                return;
            }
            catch (Exception e) { CrispFailed(e); }
        }
        GUI.Label(r, text, t.Fallback);
    }

    private static (Texture2D, GUIStyle, int, int) MakeText(string text, Txt t)
    {
        var image = CrispText.Render(text, t.Px, t.Bold);
        var px = new Color32[image.Width * image.Height];
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
            // Texture row 0 is the bottom. White, so GUI.color gives the text its colour.
            px[(image.Height - 1 - y) * image.Width + x] = new Color32(255, 255, 255, image.Alpha[y * image.Width + x]);
        var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return (tex, TextureStyle(tex, 0), image.Width, image.Height);
    }

    private void CrispFailed(Exception e)
    {
        _crispFailed = true;
        LoggerInstance.Warning("Windows text rendering failed, using Unity's: " + e.Message);
    }

    /// <summary>Rounded solid colour button: we draw the background ourselves, the GUIStyle only draws text.</summary>
    private bool FilledButton(Rect r, string text, Color bg, Color hoverBg, Txt textStyle)
    {
        var ev = Event.current;
        bool hover = ev != null && r.Contains(ev.mousePosition);
        Round(r, hover ? AccentHover : PanelBorder, 10 * S);
        Round(Inset(r, 1), hover ? hoverBg : bg, 10 * S - 1);
        bool clicked = GUI.Button(r, "", _hit!);
        Text(r, text, textStyle);
        return clicked;
    }

    // ---- text ------------------------------------------------------------------------------------
    // The default IMGUI font is a small Arial that Unity renders soft. Segoe UI (every Windows install) is a
    // dynamic OS font, so each size gets its own crisp glyphs; Semibold gives real weight instead of the
    // smeared synthetic bold. Falls back to the skin font if Windows doesn't have them.
    private static Font? _font, _fontSemi;
    private static bool _fontsTried;

    private void EnsureFonts()
    {
        if (_fontsTried) return;
        _fontsTried = true;
        // Some Font methods are stripped from this IL2CPP build ("Method unstripping failed"), so try each way of
        // getting an OS font on its own. Windows always has Segoe UI, so no installed-fonts check is needed.
        _font = LoadOsFont("Segoe UI");
        _fontSemi = _font != null ? LoadOsFont("Segoe UI Semibold") : null;
        if (_font == null) (_font, _fontSemi) = PickGameFonts();
        LoggerInstance.Msg(_font != null ? $"UI font: {_font.name}{(_fontSemi != null ? " / " + _fontSemi.name : "")}." : "Using the default font.");
    }

    // Clean sans-serif families, best first. Matched against the names of Font assets the game has loaded.
    private static readonly string[] PreferredFonts =
        { "Segoe", "Inter", "Roboto", "Open Sans", "OpenSans", "Noto Sans", "NotoSans", "Lato", "Montserrat", "Barlow", "Rubik", "Poppins", "Source Sans", "SourceSans", "Nunito", "Liberation Sans", "LiberationSans" };

    /// <summary>A regular and a bold/semibold Font asset from the game, if it ships a good sans-serif.</summary>
    private (Font?, Font?) PickGameFonts()
    {
        try
        {
            var all = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Font>());
            var fonts = new List<Font>();
            foreach (var o in all)
            {
                var f = o?.TryCast<Font>();
                if (f != null && !string.IsNullOrEmpty(f.name)) fonts.Add(f);
            }
            LoggerInstance.Msg("Fonts in game: " + (fonts.Count == 0 ? "(none)" : string.Join(", ", fonts.Select(f => f.name).Distinct())));

            static bool IsBold(string n) => n.Contains("Bold", StringComparison.OrdinalIgnoreCase) || n.Contains("Semi", StringComparison.OrdinalIgnoreCase);
            static bool IsPlain(string n) => !IsBold(n) && !n.Contains("Italic", StringComparison.OrdinalIgnoreCase) &&
                                             !n.Contains("Light", StringComparison.OrdinalIgnoreCase) && !n.Contains("Thin", StringComparison.OrdinalIgnoreCase);
            foreach (var family in PreferredFonts)
            {
                var same = fonts.Where(f => f.name.Contains(family, StringComparison.OrdinalIgnoreCase)).ToList();
                var upright = same.Where(f => !f.name.Contains("Italic", StringComparison.OrdinalIgnoreCase)).ToList();
                // Medium has slightly thicker strokes than Regular, which stays clearer at small sizes.
                var regular = upright.FirstOrDefault(f => f.name.EndsWith("-Medium", StringComparison.OrdinalIgnoreCase))
                              ?? upright.FirstOrDefault(f => IsPlain(f.name));
                if (regular == null) continue;
                var bold = upright.FirstOrDefault(f => f.name.Contains("SemiBold", StringComparison.OrdinalIgnoreCase))
                           ?? upright.FirstOrDefault(f => IsBold(f.name));
                return (regular, bold);
            }
        }
        catch (Exception e) { LoggerInstance.Msg("Couldn't look up the game's fonts: " + e.Message); }
        return (null, null);
    }

    private Font? LoadOsFont(string name)
    {
        var attempts = new (string how, Func<Font?> make)[]
        {
            ("CreateDynamicFontFromOSFont(string)", () => Font.CreateDynamicFontFromOSFont(name, 16)),
            ("CreateDynamicFontFromOSFont(string[])", () => Font.CreateDynamicFontFromOSFont(new[] { name }, 16)),
        };
        foreach (var (how, make) in attempts)
        {
            try
            {
                var f = make();
                if (f == null) continue;
                f.hideFlags = HideFlags.HideAndDontSave;
                return f;
            }
            catch (Exception e) { LoggerInstance.Msg($"Font '{name}' via {how} failed: {e.Message}"); }
        }
        return null;
    }

    private void EnsureStyles()
    {
        EnsureFill();
        EnsureFonts();
        EnsureLogo();
        float s = S;
        if (_title != null && Mathf.Approximately(s, _styleScale)) return;
        _styleScale = s;
        var baseLabel = GUI.skin.label;
        ClearTextCache();
        _hit = new GUIStyle();

        Txt Make(int size, Color color, TextAnchor anchor, bool bold = false)
        {
            var st = new GUIStyle(baseLabel)
            {
                fontSize = Mathf.RoundToInt(size * s),
                alignment = anchor,
                wordWrap = false,
                clipping = TextClipping.Clip,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
            };
            var font = bold ? (_fontSemi ?? _font) : _font;
            if (font != null) st.font = font;
            st.fontStyle = bold && (_fontSemi == null) ? FontStyle.Bold : FontStyle.Normal;
            st.normal.textColor = color;
            st.hover.textColor = color;
            st.active.textColor = color;
            st.focused.textColor = color;
            // Text-only: no background texture, so our own fills show through.
            st.normal.background = null;
            st.hover.background = null;
            st.active.background = null;
            st.focused.background = null;
            return new Txt(Mathf.RoundToInt(size * s), bold, color, anchor, st);
        }

        _title = Make(26, TextMain, TextAnchor.MiddleLeft, bold: true);
        _subtitle = Make(16, TextDim, TextAnchor.MiddleLeft);
        _name = Make(18, TextMain, TextAnchor.MiddleLeft, bold: true);
        _meta = Make(15, TextDim, TextAnchor.MiddleLeft);
        _chip = Make(14, Color.white, TextAnchor.MiddleCenter, bold: true); // tinted by GUI.color
        _buttonText = Make(16, Color.white, TextAnchor.MiddleCenter, bold: true);
        _buttonTextDark = Make(16, OnAccent, TextAnchor.MiddleCenter, bold: true);
        _tabText = Make(15, TextDim, TextAnchor.MiddleCenter, bold: true);
        _tabTextOn = Make(15, Color.white, TextAnchor.MiddleCenter, bold: true);
        _footer = Make(15, TextMain, TextAnchor.MiddleLeft);
        _empty = Make(16, TextDim, TextAnchor.MiddleCenter);
        _iconLetter = Make(16, Color.white, TextAnchor.MiddleCenter, bold: true);
        _launchTitle = Make(20, TextMain, TextAnchor.MiddleLeft, bold: true);
        _launchSub = Make(14, TextDim, TextAnchor.MiddleLeft);
        _launchWarn = Make(14, Amber, TextAnchor.MiddleLeft, bold: true);
        _chevron = Make(28, Color.white, TextAnchor.MiddleCenter, bold: true); // tinted by GUI.color

        // Status chips hug their text.
        _chipWidths.Clear();
        foreach (ModStatus st in Enum.GetValues(typeof(ModStatus)))
            _chipWidths[st] = Mathf.Round(Measure(StatusText(st), _chip) + 22 * s);
    }

    private static Color Hex(int rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

    // ==============================================================================================
    // Actions
    // ==============================================================================================

    private void Toggle(ModEntry e, bool enable)
    {
        try
        {
            ModCatalog.SetEnabled(e, enable);
            _message = e.IsSelf && !enable
                ? "You turned off this menu. Turn it back on from the S1MM app (or rename the .disabled file)."
                : e.PendingRestart ? $"{e.DisplayName} will be {(enable ? "on" : "off")} after a restart."
                : $"{e.DisplayName} is back to how it is now ({(enable ? "on" : "off")}).";
            LoggerInstance.Msg($"{(enable ? "Enabled" : "Disabled")} {e.BaseFileName}");
        }
        catch (Exception ex)
        {
            _message = "Couldn't change " + e.BaseFileName + ": " + ex.Message;
            LoggerInstance.Warning(_message);
        }
        UpdateDerived();
    }

    private static string StatusText(ModStatus s) => s switch
    {
        ModStatus.Running => "Running",
        ModStatus.OnAfterRestart => "On after restart",
        ModStatus.OffAfterRestart => "Off after restart",
        ModStatus.FailedToLoad => "Didn't load (check log)",
        _ => "Off",
    };

    private static Color StatusColor(ModStatus s) => s switch
    {
        ModStatus.Running => new Color(0.42f, 0.86f, 0.56f),
        ModStatus.OnAfterRestart or ModStatus.OffAfterRestart => new Color(1f, 0.78f, 0.3f),
        ModStatus.FailedToLoad => new Color(1f, 0.45f, 0.4f),
        _ => new Color(0.6f, 0.63f, 0.68f),
    };

    private void OpenFolder(string dir)
    {
        try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); }
        catch (Exception e) { _message = "Couldn't open folder: " + e.Message; }
    }

    private void RestartGame()
    {
        try
        {
            // Steam won't start the game while it's still running, so wait a few seconds in a hidden shell.
            // Not `timeout`: it needs a real console stdin and exits at once ("Input redirection is not
            // supported") when started hidden from a GUI process, so Steam would be asked while we're still running.
            // `ping -n 9` to loopback waits ~8 s without reading stdin.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping -n 9 127.0.0.1 >nul & start \"\" \"steam://rungameid/{SteamAppId}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch (Exception e)
        {
            // Don't quit if we couldn't schedule the relaunch; let the user decide (Quit is still there).
            _message = "Couldn't schedule a restart: " + e.Message;
            LoggerInstance.Warning(_message);
            return;
        }
        Application.Quit();
    }
}
