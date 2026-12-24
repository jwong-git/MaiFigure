using System.IO.Compression;
using System.Text.Json;

namespace MaiFigure;

/// <summary>One animation of a skin: a strip PNG with its frames side by side, 256 px cells.</summary>
internal sealed class AnimDef
{
    public string Strip { get; set; } = "";
    /// <summary>Frame names, left to right. The pet asks for frames by these names.</summary>
    public List<string> Frames { get; set; } = new();
    public double Fps { get; set; } = 6;
    public bool Loop { get; set; } = true;
    /// <summary>Optional time per frame in milliseconds (idle prop clips); overrides fps.</summary>
    public List<int>? Ms { get; set; }
    /// <summary>
    /// Instead of one strip: one PNG per frame (a single cell each). Used for long idle clips, so only
    /// the frame on screen is ever decoded, never a whole 15 MB strip.
    /// </summary>
    public List<string>? Files { get; set; }
    /// <summary>Optional playback order: frame index for each step (repeats allowed); Ms gives each step's time.</summary>
    public List<int>? Play { get; set; }

    /// <summary>How long frame i shows, in seconds.</summary>
    public double Seconds(int i)
    {
        if (Ms is not { Count: > 0 } ms) return 1.0 / (Fps > 0 ? Fps : 6);
        int t = ms[Math.Min(i, ms.Count - 1)];
        // "stepMs" sets the time of every movement step (the clip's shortest time); longer pauses keep theirs.
        if (StepMs is > 0 and int step && t <= ms.Min()) t = step;
        return Math.Max(20, t) / 1000.0;
    }

    /// <summary>Fixed time for each movement step of a clip, in ms (Sir Earl Grey: 150 for actions, 80 to bring out or put away an item).</summary>
    public int? StepMs { get; set; }
}

/// <summary>
/// An idle routine (e.g. tea: draw_tea, tea_sip, stow_tea). The pet plays the animations in order
/// now and then while idle; "loop" (one of them) repeats a random number of times in "times".
/// </summary>
internal sealed class IdleDef
{
    public List<string> Play { get; set; } = new();
    public string? Loop { get; set; }
    public int[]? Times { get; set; }
}

/// <summary>skin.json. A costume is a skin with "base": the strips it leaves out come from that skin.</summary>
internal sealed class SkinDef
{
    public string Name { get; set; } = "";
    public string? Base { get; set; }
    public string? Author { get; set; }
    /// <summary>Frame shown for a name the skin doesn't have.</summary>
    public string Fallback { get; set; } = "idle_01_up";
    /// <summary>
    /// Cell size [width, height], default 256 x 256. A taller cell (e.g. 288) adds room on top for hats
    /// or ears; the baseline stays 42 px above the bottom, so the body keeps its normal size. A wider
    /// cell (up to 320) adds room on both sides for props; the body stays centred.
    /// </summary>
    public int[]? Cell { get; set; }
    /// <summary>Optional, informational: the baseline row in the cell (cell height - 42).</summary>
    public int? Baseline { get; set; }
    /// <summary>Top of the art in normal 256-cell rows (negative = above a 256 cell). Speech bubbles sit above it.</summary>
    public double? HeadTop { get; set; }
    public Dictionary<string, AnimDef> Anims { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Process names (or game:&lt;id&gt;) that make the pet wear this skin while they run.</summary>
    public List<string> Apps { get; set; } = new();
    /// <summary>Which character this skin belongs to (Settings > Characters). Default: the ghost.</summary>
    public string Character { get; set; } = "ghost";
    /// <summary>Not loaded at all (a skin whose art isn't ready yet).</summary>
    public bool Hidden { get; set; }
    /// <summary>
    /// Optional lines file inside the skin (e.g. "lines.json"). While the skin is worn the pet says
    /// these lines whatever the Language setting (the British ghost speaks British English).
    /// </summary>
    public string? Lines { get; set; }
    /// <summary>Idle routines played now and then while idle (needs "Jump and make faces").</summary>
    public List<IdleDef> Idles { get; set; } = new();
}

/// <summary>
/// A loaded skin: its recipe plus a way to open its files. Strips are only read when a frame from
/// them is first needed (see SpriteSet), so an unused skin costs a few hundred bytes.
/// </summary>
internal sealed class Skin
{
    public string Id { get; }
    public SkinDef Def { get; }
    public Skin? BaseSkin { get; internal set; }
    public bool BuiltIn { get; }
    private readonly Func<string, Stream?> _open;
    private readonly Dictionary<string, (string anim, int index)> _frames = new(StringComparer.Ordinal);

    public Skin(string id, SkinDef def, Func<string, Stream?> open, bool builtIn)
    {
        Id = id; Def = def; _open = open; BuiltIn = builtIn;
        foreach (var (anim, a) in def.Anims)
            for (int i = 0; i < a.Frames.Count; i++) _frames.TryAdd(a.Frames[i], (anim, i));
    }

    public string Name => string.IsNullOrWhiteSpace(Def.Name) ? Id : Def.Name;

    /// <summary>Finds which skin (this one or its base) draws a frame, and where in which strip.</summary>
    public bool TryFind(string frame, out Skin owner, out AnimDef anim, out int index)
    {
        for (Skin? s = this; s != null; s = s.BaseSkin)
            if (s._frames.TryGetValue(frame, out var hit))
            {
                owner = s; anim = s.Def.Anims[hit.anim]; index = hit.index;
                return true;
            }
        owner = this; anim = null!; index = 0;
        return false;
    }

    /// <summary>Animation settings (fps, loop) from this skin or its base.</summary>
    public AnimDef? Anim(string name)
    {
        for (Skin? s = this; s != null; s = s.BaseSkin)
            if (s.Def.Anims.TryGetValue(name, out var a)) return a;
        return null;
    }

    public string FallbackFrame
    {
        get
        {
            for (Skin? s = this; s != null; s = s.BaseSkin)
                if (s._frames.ContainsKey(s.Def.Fallback)) return s.Def.Fallback;
            return Def.Fallback;
        }
    }

    public Stream? Open(string file) => _open(file);

    private LinesConfig? _lines;
    private bool _linesRead;

    /// <summary>The skin's own lines (see SkinDef.Lines), read once; null when it has none.</summary>
    public LinesConfig? OwnLines()
    {
        if (_linesRead) return _lines;
        _linesRead = true;
        if (string.IsNullOrWhiteSpace(Def.Lines)) return null;
        try
        {
            using var s = _open(Def.Lines);
            if (s == null) { Log.Write($"Skin {Id}: {Def.Lines} not found"); return null; }
            using var r = new StreamReader(s);
            _lines = ConfigStore.ParseLines(r.ReadToEnd());
        }
        catch (Exception ex) { Log.Write($"Skin {Id}: could not read {Def.Lines}: {ex.Message}"); }
        return _lines;
    }

    /// <summary>Height of this skin's own cells: 256, or taller (up to 512) for hats and ears.</summary>
    public int CellHeight => Def.Cell is { Length: 2 } c && c[0] >= 256 && c[0] <= 512 && c[1] >= 256 && c[1] <= 512 ? c[1] : 256;

    /// <summary>Width of this skin's cells: 256, or wider (up to 512) for props held out to the side.</summary>
    public int CellWidth => Def.Cell is { Length: 2 } c && c[0] >= 256 && c[0] <= 512 && c[1] >= 256 && c[1] <= 512 ? c[0] : 256;

    /// <summary>Top of the art in 256-cell rows, for placing speech bubbles.</summary>
    public double HeadTop => Def.HeadTop ?? 40 - (CellHeight - 256);
}

/// <summary>
/// The skins the pet can wear: the built-in ones, plus every skin in %APPDATA%\MaiFigure\skins,
/// either a .maiskin file (a zip with skin.json and its strips) or a folder with a skin.json.
/// </summary>
internal static class SkinLibrary
{
    public const string DefaultId = "ghost";

    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaiFigure", "skins");

    private static Skin? _ghost;

    /// <summary>The built-in ghost, always there.</summary>
    public static Skin Ghost => _ghost ??= LoadBuiltIn(DefaultId)!;

    private static Skin? _yukino;
    private static bool _yukinoTried;

    /// <summary>Yukino, the second figure (v2.0 trial), or null if her art isn't built in. Not in the ghost's skin list.</summary>
    public static Skin? Yukino
    {
        get
        {
            if (!_yukinoTried) { _yukinoTried = true; _yukino = LoadBuiltIn("yukino"); }
            return _yukino;
        }
    }

    private static readonly string[] BuiltInIds = { "ghost", "british", "coding", "endfield", "uma", "momo" };

    /// <summary>Built-in skins first, then the user's. A skin that can't be read is logged and skipped.</summary>
    public static List<Skin> LoadAll()
    {
        var list = new List<Skin> { Ghost };
        foreach (var id in BuiltInIds.Skip(1))
            if (LoadBuiltIn(id) is { } s) list.Add(s);
        try
        {
            if (Directory.Exists(Folder))
            {
                foreach (var file in Directory.GetFiles(Folder, "*.maiskin").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    Add(list, LoadZip(file));
                foreach (var dir in Directory.GetDirectories(Folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    if (File.Exists(Path.Combine(dir, "skin.json"))) Add(list, LoadFolder(dir));
            }
        }
        catch (Exception ex) { Log.Write("Could not list skins: " + ex.Message); }
        list.RemoveAll(s => s.Def.Hidden && s != Ghost);

        // Costumes find their base by id. A missing base falls back to the ghost.
        foreach (var s in list)
            if (s.Def.Base is { Length: > 0 } b && !b.Equals(s.Id, StringComparison.OrdinalIgnoreCase))
                s.BaseSkin = list.FirstOrDefault(o => o.Id.Equals(b, StringComparison.OrdinalIgnoreCase) && o.Def.Base == null) ?? Ghost;
        return list;
    }

    private static void Add(List<Skin> list, Skin? s)
    {
        if (s == null) return;
        if (list.Any(o => o.Id.Equals(s.Id, StringComparison.OrdinalIgnoreCase)))
        {
            Log.Write($"Skin '{s.Id}' skipped: a skin with that name is already loaded");
            return;
        }
        list.Add(s);
    }

    private static Skin? LoadBuiltIn(string id)
    {
        var asm = typeof(SkinLibrary).Assembly;
        Stream? Open(string f) => asm.GetManifestResourceStream($"skins.{id}.{f.Replace('/', '.').Replace('\\', '.')}");
        return Parse(id, Open, builtIn: true, where: "built-in");
    }

    /// <summary>Loads one skin folder outside the skins folder (self-test data), with the ghost as base.</summary>
    public static Skin? LoadTestFolder(string dir)
    {
        var s = Directory.Exists(dir) ? LoadFolder(dir) : null;
        if (s?.Def.Base != null) s.BaseSkin = Ghost;
        return s;
    }

    private static Skin? LoadFolder(string dir)
    {
        string id = Path.GetFileName(dir).ToLowerInvariant();
        Stream? Open(string f)
        {
            string p = Path.GetFullPath(Path.Combine(dir, f));
            return p.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) && File.Exists(p) ? File.OpenRead(p) : null;
        }
        return Parse(id, Open, builtIn: false, where: dir);
    }

    private static Skin? LoadZip(string file)
    {
        string id = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        // The zip is opened only for a moment each time a file is read, so it isn't locked.
        Stream? Open(string f)
        {
            try
            {
                using var zip = ZipFile.OpenRead(file);
                var e = zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(f, StringComparison.OrdinalIgnoreCase))
                        ?? zip.Entries.FirstOrDefault(x => x.Name.Equals(f, StringComparison.OrdinalIgnoreCase));
                if (e == null || e.Length > 32 << 20) return null;
                var ms = new MemoryStream((int)e.Length);
                using (var s = e.Open()) s.CopyTo(ms);
                ms.Position = 0;
                return ms;
            }
            catch (Exception ex) { Log.Write($"Could not read {f} from {Path.GetFileName(file)}: {ex.Message}"); return null; }
        }
        return Parse(id, Open, builtIn: false, where: file);
    }

    private static Skin? Parse(string id, Func<string, Stream?> open, bool builtIn, string where)
    {
        try
        {
            using var s = open("skin.json");
            if (s == null) { if (!builtIn) Log.Write($"Skin {where}: no skin.json"); return null; }
            var def = JsonSerializer.Deserialize<SkinDef>(s, Options);
            if (def == null || (def.Anims.Count == 0 && def.Base == null)) { Log.Write($"Skin {where}: no animations"); return null; }
            def.Anims = new Dictionary<string, AnimDef>(def.Anims, StringComparer.OrdinalIgnoreCase);
            return new Skin(id, def, open, builtIn);
        }
        catch (Exception ex)
        {
            Log.Write($"Skin {where} skipped: {ex.Message}");
            return null;
        }
    }
}
