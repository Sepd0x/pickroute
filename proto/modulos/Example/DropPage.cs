using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pickroute.Modules;

namespace WeeklyDrop;

/// <summary>What the module keeps, in its own data folder (the only folder it can write).</summary>
sealed class DropState
{
    /// <summary>The reset day and hour in UTC. Wednesday 01:00 is a guess to check against Valve's; the page lets you change it.</summary>
    public DayOfWeek ResetDay { get; set; } = DayOfWeek.Wednesday;
    public int ResetHourUtc { get; set; } = 1;
    public bool Remind { get; set; } = true;
    public int RemindHours { get; set; } = 6;
    public List<Claim> Claimed { get; set; } = [];
    public string? RemindedWeek { get; set; }
}

sealed record Claim(string Week, DateTime At);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DropState))]
partial class DropJson : JsonSerializerContext;

/// <summary>
/// The Weekly drop page. Everything it shows is built here as blocks (header, status, buttons, toggle, fields, list, table,
/// empty); the app draws them. The countdown is redrawn every 20 s, and the module tells the automations when the reset passes
/// and when a few hours are left on a week not claimed.
/// </summary>
sealed class DropPage(ModuleClient app)
{
    readonly object _gate = new();
    readonly string _file = Path.Combine(app.Welcome.DataDir, "state.json");
    DropState _s = new();
    DateTime _lastTick = DateTime.UtcNow;

    public async Task StartAsync()
    {
        _s = Load();
        app.OnUi = OnUi;
        app.OnAction = OnAction;
        await app.ShowAsync(Page(DateTime.UtcNow));
        _ = Task.Run(Tick);
    }

    DropState Load()
    {
        try { return File.Exists(_file) ? JsonSerializer.Deserialize(File.ReadAllText(_file), DropJson.Default.DropState) ?? new() : new(); }
        catch (Exception) { return new(); }
    }

    void Save() => File.WriteAllText(_file, JsonSerializer.Serialize(_s, DropJson.Default.DropState));

    DateTime LastReset(DateTime now)
    {
        var d = now.Date.AddHours(_s.ResetHourUtc);
        while (d.DayOfWeek != _s.ResetDay || d > now) d = d.AddDays(-1);
        return d;
    }

    static string Key(DateTime reset) => reset.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static string Span(TimeSpan t) => t.TotalHours >= 24 ? $"{(int)t.TotalDays} d {t.Hours} h" : t.TotalMinutes >= 60 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

    bool ClaimedNow(DateTime now) => _s.Claimed.Any(c => c.Week == Key(LastReset(now)));

    UiPage Page(DateTime now)
    {
        lock (_gate)
        {
            var last = LastReset(now);
            var next = last.AddDays(7);
            var left = next - now;
            var claimed = ClaimedNow(now);
            UiStatus status = claimed
                ? new("Claimed this week", Tone.Good, $"Next reset in {Span(left)}")
                : _s.Remind && left.TotalHours <= _s.RemindHours
                    ? new($"{Span(left)} left and this week isn't claimed", Tone.Warn)
                    : new($"Resets in {Span(left)}", Tone.Neutral, next.ToString("dddd d MMM, HH:mm", CultureInfo.InvariantCulture) + " UTC");

            var nodes = new List<UiNode>
            {
                new UiHeader("Weekly drop", "Counts down to the weekly reset and remembers the weeks you claimed."),
                status with { Id = "state" },
                new UiButtons([
                    new UiButton("mark", "Mark this week as claimed", ButtonKind.Primary, !claimed),
                    new UiButton("undo", "Undo", ButtonKind.Normal, claimed),
                ]),
            };
            if (!app.Has("notify"))
                nodes.Add(new UiStatus("Notifications are off for this module", Tone.Warn, "Turn them on in Settings > Modules > Weekly drop."));
            nodes.Add(new UiGroup("Reminder",
            [
                new UiToggle("Remind me before the reset", _s.Remind, "A Windows notification when the week isn't claimed yet.") { Id = "remind" },
                new UiField("Hours before", _s.RemindHours.ToString(CultureInfo.InvariantCulture), FieldKind.Number, "1 to 72", 2) { Id = "hours" },
            ]));
            nodes.Add(new UiGroup("Reset time (UTC)",
            [
                new UiField("Day", _s.ResetDay.ToString(), FieldKind.Text, "Wednesday", 9) { Id = "day" },
                new UiField("Hour", _s.ResetHourUtc.ToString(CultureInfo.InvariantCulture), FieldKind.Number, "0 to 23", 2) { Id = "hour" },
            ]));
            nodes.Add(new UiGroup("Next resets",
            [
                new UiList([.. Enumerable.Range(0, 3).Select(i =>
                {
                    var r = next.AddDays(7 * i);
                    return new UiListItem("r" + i, r.ToString("dddd d MMM, HH:mm", CultureInfo.InvariantCulture) + " UTC", "in " + Span(r - now));
                })]) { Id = "next" },
            ]));
            nodes.Add(new UiGroup("Claimed weeks",
            [
                new UiTable(["Week of", "Claimed"],
                    [.. _s.Claimed.OrderByDescending(c => c.Week).Take(52).Select(c => new[] { c.Week, c.At.ToLocalTime().ToString("d MMM, HH:mm", CultureInfo.InvariantCulture) })],
                    new UiEmpty("No weeks yet", "Mark a week as claimed and it shows here.")),
            ]));
            return new UiPage("Weekly drop", [.. nodes]);
        }
    }

    async Task OnUi(UiEvent e)
    {
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            switch (e.Node)
            {
                case "mark": Mark(now); break;
                case "undo": _s.Claimed.RemoveAll(c => c.Week == Key(LastReset(now))); break;
                case "remind": _s.Remind = e.Value == "true"; break;
                case "hours" when int.TryParse(e.Value, out var h) && h is >= 1 and <= 72: _s.RemindHours = h; break;
                case "hour" when int.TryParse(e.Value, out var h) && h is >= 0 and <= 23: _s.ResetHourUtc = h; break;
                case "day" when Enum.TryParse<DayOfWeek>(e.Value, true, out var d) && Enum.IsDefined(d): _s.ResetDay = d; break;
            }
            Save();
        }
        await app.ShowAsync(Page(now));
    }

    void Mark(DateTime now)
    {
        var key = Key(LastReset(now));
        if (_s.Claimed.All(c => c.Week != key)) _s.Claimed.Add(new Claim(key, now));
    }

    async Task<string?> OnAction(RunAction a)
    {
        if (a.Action != "mark-claimed") return $"no action \"{a.Action}\"";
        var now = DateTime.UtcNow;
        lock (_gate) { Mark(now); Save(); }
        await app.ShowAsync(Page(now));
        return null;
    }

    async Task Tick()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync())
        {
            var now = DateTime.UtcNow;
            bool reset, remind;
            lock (_gate)
            {
                reset = LastReset(now) > _lastTick;
                var week = Key(LastReset(now));
                var left = LastReset(now).AddDays(7) - now;
                remind = _s.Remind && !ClaimedNow(now) && left.TotalHours <= _s.RemindHours && _s.RemindedWeek != week;
                if (remind) { _s.RemindedWeek = week; Save(); }
                _lastTick = now;
            }
            if (reset) await app.FireAsync("reset");
            if (remind)
            {
                await app.FireAsync("unclaimed");
                if (app.Has("notify")) await app.CallAsync("notify.show", "The weekly drop resets soon and this week isn't claimed.");
            }
            await app.ShowAsync(Page(now));
        }
    }
}
