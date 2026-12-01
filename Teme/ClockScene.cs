// Varianta A: ceasul analogic (desenat în întregime de fragment shader, pe un singur dreptunghi).
using OpenTK.Mathematics;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace Egc;

/// <summary>
/// Tema 7, varianta A: un ceas analogic desenat de Shaders/clock.frag pe un singur Quad.
/// Partea de C# doar „ține ora”: pornește de la ora calculatorului din momentul lansării și avansează
/// cu timpul de JOC (dt), deci P oprește ceasul, iar [ și ] îl încetinesc / accelerează.
/// Din ora asta calculez unghiurile acelor și le trimit ca uniforme; restul (cadran, ramă,
/// 60 de gradații, ace, faza lunii) se desenează în shader, pixel cu pixel.
///
/// Taste proprii: Space = trece lin între tema de zi și tema de noapte (Tween pe uNight).
/// Parametri reglabili (↑ ↓, ← →): ceas.uRimWidth, ceas.uHandWidth, ceas.uShowMoon.
/// </summary>
public sealed class ClockScene : Scene
{
    private const string ToggleTheme = "ceas: zi / noapte";

    // Cât durează „saltul” secundarului de la o secundă la următoarea (o mișcare scurtă, EaseOut).
    private const float SecondJump = 0.15f;

    // Luna nouă de referință (6 ianuarie 2000, 18:14 UTC) și durata unui ciclu lunar, în zile.
    private static readonly DateTime KnownNewMoon = new(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);
    private const double SynodicMonth = 29.530588853;

    private Material _clock = null!;

    // Ora afișată, în secunde de la miezul nopții. O țin în double ca să nu pierd precizie după ore de rulare.
    private double _clockSeconds;

    // Momentul pornirii (pentru faza lunii), plus cât timp de joc a trecut de atunci.
    private DateTime _startUtc;
    private double _elapsed;

    // Tranziția zi ↔ noapte: un singur număr, 0 = zi, 1 = noapte, trimis în shader ca uNight.
    private Tween _night = null!;
    private bool _isNight;

    // Valorile calculate la ultimul cadru (le țin ca să le pot afișa în Status / Describe).
    private float _hourAngle, _minuteAngle, _secondAngle, _moonPhase;

    public override string Name => "temă: ceasul";

    public override IEnumerable<string> ActionNames => new[] { ToggleTheme };

    public override string Status => $"ora {FormatTime()} | {(_isNight ? "noapte" : "zi")}";

    protected override void Load(Input input)
    {
        CameraPosition = new Vector3(0.0f, 2.0f, 4.6f);
        CameraTarget = new Vector3(0.0f, 1.85f, 0.0f);

        input.Bind(ToggleTheme, Keys.Space);

        Mesh grid = AddMesh(Shapes.Grid(10, 1.0f, new Color4(0.30f, 0.33f, 0.38f, 1.0f)));
        Mesh quad = AddMesh(Shapes.Quad(3.0f, 3.0f));
        Mesh post = AddMesh(Shapes.ShadedCylinder(0.06f, 1.0f, 12));

        AddObject("podea", grid);

        // Materialul ceasului. Param = uniformele pe care le pot regla cu săgețile în timpul rulării.
        _clock = AddMaterial("ceas", "procedural.vert", "clock.frag")
            .Param("uRimWidth", 0.01f, 0.08f, 0.03f)
            .Param("uHandWidth", 0.004f, 0.025f, 0.011f)
            .Param("uShowMoon", 0, 1, 1);

        // E transparent pentru că în afara cadranului rotund shaderul pune alfa 0,
        // deci colțurile dreptunghiului nu trebuie să se vadă.
        _clock.Transparent = true;

        // Culorile temelor. În shader le amestec după uNight, deci nu trebuie să le schimb din C#.
        _clock.Uniforms.Set("uDayFace", new Vector3(0.96f, 0.94f, 0.88f));
        _clock.Uniforms.Set("uNightFace", new Vector3(0.06f, 0.08f, 0.15f));
        _clock.Uniforms.Set("uDayInk", new Vector3(0.12f, 0.13f, 0.17f));
        _clock.Uniforms.Set("uNightInk", new Vector3(0.70f, 0.95f, 0.85f));
        _clock.Uniforms.Set("uAccent", new Vector3(0.90f, 0.25f, 0.15f));

        // Tween de la 0 la 0: practic „stă” pe zi până apăs Space.
        _night = Tween.Float(0.0f, 0.0f, 1.2f, Easing.EaseInOut);
        _clock.Uniforms.Set("uNight", 0.0f);

        // Ceasul pornește de la ora reală a calculatorului; de aici încolo merge cu timpul de joc.
        _startUtc = DateTime.UtcNow;
        _clockSeconds = DateTime.Now.TimeOfDay.TotalSeconds;
        UpdateHands();

        SceneObject clock = AddObject("ceas", quad, _clock);
        clock.Transform.Position = new Vector3(0.0f, 2.0f, 0.0f);

        // Un stâlp sub ceas, ca să se vadă că în afara cadranului dreptunghiul e chiar transparent.
        SceneObject stand = AddObject("stâlp", post);
        stand.Transform.Position = new Vector3(0.0f, 0.5f, -0.3f);
        stand.Tint = new Color4(0.55f, 0.57f, 0.62f, 1.0f);
    }

    public override void Update(float dt, Input input)
    {
        base.Update(dt, input);

        // dt e timpul de JOC: 0 în pauză, scalat cu [ și ]. Așa ceasul respectă automat pauza.
        _clockSeconds = (_clockSeconds + dt) % 86400.0;   // după miezul nopții o iau de la 0
        _elapsed += dt;

        // Space: pornesc tranziția lină spre cealaltă temă, din valoarea curentă
        // (dacă apăs din nou în mijlocul tranziției, se întoarce lin de unde a rămas).
        if (input.WasPressed(ToggleTheme))
        {
            _isNight = !_isNight;
            _night.GoTo(_isNight ? 1.0f : 0.0f, 1.2f);
            ConsolePanel.PrintMessage($"ceas: tema de {(_isNight ? "noapte" : "zi")}");
        }
        _night.Update(dt);

        UpdateHands();
    }

    /// <summary>Calculează unghiurile acelor și faza lunii din ora curentă și le pune în uniforme.</summary>
    private void UpdateHands()
    {
        double total = _clockSeconds;
        double hours = total / 3600.0;          // ore cu zecimale, de la 0 la 24
        double minutes = total / 60.0 % 60.0;   // minute cu zecimale, de la 0 la 60

        // Orarul și minutarul merg continuu: 30° pe oră (360 / 12), respectiv 6° pe minut (360 / 60).
        _hourAngle = (float)(hours % 12.0 * 30.0);
        _minuteAngle = (float)(minutes * 6.0);

        // Secundarul „sare”: stă pe secunda curentă și, în primele SecondJump secunde după fiecare
        // secundă nouă, trece repede la poziția nouă cu EaseOut (pornește iute și frânează la sosire).
        // Pornesc de la secunda anterioară și adaug progresul săriturii (între 0 și 1).
        double whole = Math.Floor(total);
        float fraction = (float)(total - whole);
        float jump = Easing.EaseOut(MathF.Min(fraction / SecondJump, 1.0f));
        double seconds = (whole - 1.0) % 60.0 + jump;
        _secondAngle = (float)(seconds * 6.0);

        // Faza lunii: câte cicluri lunare au trecut de la o lună nouă cunoscută; păstrez doar partea fracționară.
        double days = (_startUtc - KnownNewMoon).TotalDays + _elapsed / 86400.0;
        _moonPhase = (float)(days / SynodicMonth % 1.0);

        _clock.Uniforms.Set("uHourAngle", _hourAngle);
        _clock.Uniforms.Set("uMinuteAngle", _minuteAngle);
        _clock.Uniforms.Set("uSecondAngle", _secondAngle);
        _clock.Uniforms.Set("uMoonPhase", _moonPhase);
        _clock.Uniforms.Set("uNight", _night.Scalar);
    }

    private string FormatTime()
    {
        var t = TimeSpan.FromSeconds(Math.Floor(_clockSeconds));
        return $"{t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    private string MoonName()
    {
        // Împart ciclul în 8 părți egale, centrate pe fazele „principale”.
        string[] names =
        {
            "lună nouă", "semilună în creștere", "primul pătrar", "lună gibboasă în creștere",
            "lună plină", "lună gibboasă în descreștere", "ultimul pătrar", "semilună în descreștere",
        };
        return names[(int)MathF.Floor(_moonPhase * 8.0f + 0.5f) % 8];
    }

    public override IEnumerable<string> Describe()
    {
        foreach (string line in base.Describe()) yield return line;
        yield return $"Ora ceasului   : {FormatTime()}";
        yield return $"Unghiuri       : orar {_hourAngle:0.0}°, minutar {_minuteAngle:0.0}°, secundar {_secondAngle:0.0}°";
        yield return $"Tema           : {(_isNight ? "noapte" : "zi")} (uNight = {_night.Scalar:0.00})";
        yield return $"Faza lunii     : {_moonPhase:0.000} ({MoonName()})";
    }
}
