using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using SuperHA.Core.Dashboard;
using SuperHA.Core.HomeAssistant;

namespace SuperHA;

/// <summary>
/// Draws the dashboard in pure black and white, sized for the Supernote Nomad (1404 × 1872)
/// and Manta (1920 × 2560) in either orientation. Everything is drawn on a Canvas: no
/// animations, no greys that ghost, and a full redraw only when data actually changes.
/// </summary>
internal sealed class BoardView : View
{
    private const float Margin = 48, Gap = 24, HeaderHeight = 140, TileHeight = 220, Corner = 18;

    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias) { StrokeWidth = 4 };
    private readonly TextPaint _text = new(PaintFlags.AntiAlias);
    private readonly GestureDetector _gestures;
    private readonly List<(RectF Rect, EntityState State)> _hitBoxes = [];

    private IReadOnlyList<EntityState> _states = [];
    private IReadOnlyList<TileConfig> _tiles = [];
    private string? _message;
    private string? _status;

    public event EventHandler<EntityState>? TileTapped;
    public event EventHandler? LongPressed;

    public string Title { get; set; } = "Home";

    public BoardView(Context context) : base(context)
    {
        _stroke.SetStyle(Paint.Style.Stroke);
        _text.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Normal));
        _gestures = new GestureDetector(context, new Listener(this));
    }

    public void ShowMessage(string message)
    {
        _message = message;
        _states = [];
        Invalidate();
    }

    public void ShowStates(IReadOnlyList<EntityState> states, IReadOnlyList<TileConfig> tiles, DateTimeOffset at)
    {
        _message = null;
        _states = states;
        _tiles = tiles;
        _status = $"Updated {at:HH:mm}";
        Invalidate();
    }

    public void ShowError(string error)
    {
        _status = $"Offline: {error}";
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        canvas.DrawColor(Color.White);
        _hitBoxes.Clear();
        DrawHeader(canvas);

        if (_message is not null)
        {
            DrawCentered(canvas, _message, Height / 2f);
            return;
        }

        var columns = Width > Height ? 4 : 3;
        var tileWidth = (Width - 2 * Margin - (columns - 1) * Gap) / columns;
        for (var i = 0; i < _states.Count; i++)
        {
            var left = Margin + i % columns * (tileWidth + Gap);
            var top = Margin + HeaderHeight + i / columns * (TileHeight + Gap);
            if (top + TileHeight > Height - Margin) break; // TODO: paging once there are more tiles than fit
            var rect = new RectF(left, top, left + tileWidth, top + TileHeight);
            DrawTile(canvas, rect, _states[i]);
            _hitBoxes.Add((rect, _states[i]));
        }
    }

    private void DrawHeader(Canvas canvas)
    {
        _text.Color = Color.Black;
        _text.TextSize = 72;
        _text.FakeBoldText = true;
        canvas.DrawText(Title, Margin, Margin + 72, _text);

        _text.FakeBoldText = false;
        _text.TextSize = 32;
        if (_status is not null)
        {
            var w = _text.MeasureText(_status);
            canvas.DrawText(_status, Width - Margin - w, Margin + 64, _text);
        }

        _fill.Color = Color.Black;
        canvas.DrawRect(Margin, Margin + HeaderHeight - Gap - 4, Width - Margin, Margin + HeaderHeight - Gap, _fill);
    }

    private void DrawTile(Canvas canvas, RectF rect, EntityState state)
    {
        var active = TileFormatter.IsToggleable(state) && state.State == "on";
        _fill.Color = Color.Black;
        if (active) canvas.DrawRoundRect(rect, Corner, Corner, _fill);
        else canvas.DrawRoundRect(rect, Corner, Corner, _stroke);

        var tile = _tiles.FirstOrDefault(t => t.EntityId == state.EntityId);
        _text.Color = active ? Color.White : Color.Black;

        _text.TextSize = 32;
        _text.FakeBoldText = false;
        var label = TextUtils.Ellipsize(TileFormatter.Label(state, tile), _text, rect.Width() - 48, TextUtils.TruncateAt.End)!.ToString();
        canvas.DrawText(label, rect.Left + 24, rect.Top + 56, _text);

        _text.TextSize = 72;
        _text.FakeBoldText = true;
        var value = TextUtils.Ellipsize(TileFormatter.Value(state), _text, rect.Width() - 48, TextUtils.TruncateAt.End)!.ToString();
        canvas.DrawText(value, rect.Left + 24, rect.Bottom - 40, _text);
    }

    private void DrawCentered(Canvas canvas, string text, float centerY)
    {
        _text.Color = Color.Black;
        _text.TextSize = 40;
        _text.FakeBoldText = false;
        var lines = text.Split('\n');
        var y = centerY - (lines.Length - 1) * 30;
        foreach (var line in lines)
        {
            canvas.DrawText(line, (Width - _text.MeasureText(line)) / 2, y, _text);
            y += 60;
        }
    }

    public override bool OnTouchEvent(MotionEvent? e) => e is not null && _gestures.OnTouchEvent(e) || base.OnTouchEvent(e);

    private sealed class Listener(BoardView view) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) => true;

        public override bool OnSingleTapUp(MotionEvent e)
        {
            foreach (var (rect, state) in view._hitBoxes)
            {
                if (!rect.Contains(e.GetX(), e.GetY())) continue;
                view.TileTapped?.Invoke(view, state);
                return true;
            }
            return false;
        }

        public override void OnLongPress(MotionEvent e) => view.LongPressed?.Invoke(view, EventArgs.Empty);
    }
}
