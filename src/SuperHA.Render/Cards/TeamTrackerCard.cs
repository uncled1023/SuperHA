using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>custom:teamtracker-card</c> for the Team Tracker integration's sensor: your team and the
/// opponent as big abbreviations (logos would be colour images), with what matters for the game's
/// state: kickoff time and venue before (PRE), score, clock and last play during (IN), and the
/// result after (POST). Honours <c>show_league</c> and <c>show_rank</c>.
/// </summary>
public sealed class TeamTrackerCard(JsonElement config) : Card(config)
{
    private const float Height = 200;

    public override int DefaultGridColumns => 12;

    public override float Measure(RenderContext ctx, float width) => Height;

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var s = ctx.State(Config.Str("entity"));
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        if (s is null)
        {
            ctx.TextMiddle("not found", left, rect.Top + 30, 16, Weight.Regular, t.Rule);
            return;
        }

        var status = s.State.ToUpperInvariant();
        string A(string key) => s.GetString(key) ?? "";

        // Top line: league, and the game's status.
        var top = rect.Top + t.Pad + 8;
        if (Config.Bool("show_league") ?? true)
            ctx.TextMiddle(A("league_name").ToUpperInvariant(), left, top, 12, Weight.Medium, t.Soft, maxWidth: (right - left) * 0.55f);
        var statusText = status switch
        {
            "PRE" => A("kickoff_in"),
            "IN" => A("clock"),
            "POST" => "Final",
            _ => "",
        };
        ctx.TextMiddle(statusText, right, top, 13, status == "IN" ? Weight.Bold : Weight.Medium, status == "IN" ? t.Ink : t.Soft,
            SKTextAlign.Right, (right - left) * 0.4f);

        if (status is "BYE" or "NOT_FOUND")
        {
            ctx.TextMiddle(Abbr(s, "team"), rect.MidX, rect.Top + 84, 40, Weight.Bold, align: SKTextAlign.Center);
            ctx.TextMiddle(status == "BYE" ? "Bye week" : "No game scheduled", rect.MidX, rect.Top + 130, 17, Weight.Medium, align: SKTextAlign.Center);
            if (A("api_message") is { Length: > 0 } message)
                ctx.TextMiddle(message, rect.MidX, rect.Top + 156, 13, Weight.Regular, t.Soft, SKTextAlign.Center, right - left);
            return;
        }

        // Teams either side, the middle for time or score.
        var sideWidth = (right - left) * 0.34f;
        DrawTeam(ctx, s, "team", left + sideWidth / 2, rect.Top + 60, sideWidth);
        DrawTeam(ctx, s, "opponent", right - sideWidth / 2, rect.Top + 60, sideWidth);

        var mid = rect.MidX;
        if (status == "PRE")
        {
            if (DateTimeOffset.TryParse(A("date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                var local = date.LocalDateTime;
                ctx.TextMiddle(local.ToString("ddd d MMM", CultureInfo.CurrentCulture), mid, rect.Top + 78, 16, Weight.Medium, align: SKTextAlign.Center);
                ctx.TextMiddle(local.ToString("t", CultureInfo.CurrentCulture), mid, rect.Top + 104, 24, Weight.Bold, align: SKTextAlign.Center);
            }
            else ctx.TextMiddle("vs", mid, rect.Top + 90, 18, Weight.Medium, t.Soft, SKTextAlign.Center);
        }
        else
        {
            var team = A("team_score");
            var opponent = A("opponent_score");
            var teamWon = s.Attributes.TryGetValue("team_winner", out var tw) && tw.ValueKind == JsonValueKind.True;
            var opponentWon = s.Attributes.TryGetValue("opponent_winner", out var ow) && ow.ValueKind == JsonValueKind.True;
            ctx.TextMiddle(team, mid - 14, rect.Top + 92, 40, teamWon || status == "IN" ? Weight.Bold : Weight.Regular, align: SKTextAlign.Right);
            ctx.TextMiddle("–", mid, rect.Top + 92, 28, Weight.Regular, t.Soft, SKTextAlign.Center);
            ctx.TextMiddle(opponent, mid + 14, rect.Top + 92, 40, opponentWon || status == "IN" ? Weight.Bold : Weight.Regular);
            if (status == "IN" && Situation(s) is { Length: > 0 } situation)
                ctx.TextMiddle(situation, mid, rect.Top + 126, 13, Weight.Medium, t.Soft, SKTextAlign.Center, sideWidth * 0.9f);
        }

        // Bottom line: where and on what (before), what just happened (during), or where (after).
        var bottomText = status switch
        {
            "PRE" => Join(A("venue"), A("location"), A("tv_network")),
            "IN" => A("last_play"),
            _ => Join(A("venue"), A("series_summary")),
        };
        ctx.Line(left, rect.Bottom - t.Pad - 34, right, rect.Bottom - t.Pad - 34, t.Rule, 1);
        ctx.TextMiddle(bottomText, rect.MidX, rect.Bottom - t.Pad - 14, 13, Weight.Regular, t.Soft, SKTextAlign.Center, right - left);
    }

    private void DrawTeam(RenderContext ctx, EntityState s, string side, float cx, float top, float width)
    {
        var t = ctx.Theme;
        var winner = s.State.Equals("POST", StringComparison.OrdinalIgnoreCase)
            && s.Attributes.TryGetValue(side + "_winner", out var w) && w.ValueKind == JsonValueKind.True;
        var badge = new SKRect(cx - 40, top - 4, cx + 40, top + 52);
        if (winner) ctx.Fill(badge, t.Ink, 12); else ctx.Stroke(badge, t.Ink, 2, 12);
        ctx.TextMiddle(Abbr(s, side), cx, badge.MidY, 26, Weight.Bold, winner ? t.Paper : t.Ink, SKTextAlign.Center, badge.Width - 8);

        var rank = Config.Bool("show_rank") != false && s.GetNumber(side + "_rank") is { } r && r > 0 ? $"#{r:0} " : "";
        ctx.TextMiddle(rank + (s.GetString(side + "_name") ?? ""), cx, top + 72, 15, Weight.Medium, align: SKTextAlign.Center, maxWidth: width);
        if (s.GetString(side + "_record") is { Length: > 0 } record)
            ctx.TextMiddle(record, cx, top + 92, 12, Weight.Regular, t.Soft, SKTextAlign.Center, width);
    }

    private static string Abbr(EntityState s, string side) =>
        s.GetString(side + "_abbr") is { Length: > 0 } abbr ? abbr : (s.GetString(side + "_name") ?? "?")[..Math.Min(3, (s.GetString(side + "_name") ?? "?").Length)].ToUpperInvariant();

    /// <summary>Sport-specific detail during play: outs and count for baseball, down and distance for football.</summary>
    private static string Situation(EntityState s)
    {
        if (s.GetNumber("outs") is { } outs)
        {
            var count = s.GetNumber("balls") is { } b && s.GetNumber("strikes") is { } k ? $" · {b:0}-{k:0}" : "";
            return $"{outs:0} out{(outs == 1 ? "" : "s")}{count}";
        }
        return s.GetString("down_distance_text") ?? "";
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));
}
