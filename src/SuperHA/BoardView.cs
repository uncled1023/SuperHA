using Android.Content;
using Android.Views;
using SkiaSharp.Views.Android;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render;
using SuperHA.Render.Layout;

namespace SuperHA;

/// <summary>
/// The screen. All drawing is done by <see cref="DashboardRenderer"/>, the same code the HA
/// add-on uses for its preview, so this view only hosts the canvas and handles touch.
/// </summary>
internal sealed class BoardView : SKCanvasView
{
    private readonly GestureDetector _gestures;
    private IReadOnlyList<HitRegion> _hits = [];

    private Dashboard? _dashboard;
    private Func<string, EntityState?> _states = _ => null;
    private int _viewIndex;
    private string? _status;
    private (string Title, string Text)? _message = ("SuperHA", "Starting…");
    private RenderData _data = RenderData.Empty;
    private int _page;
    private int _pageCount = 1;

    public event EventHandler<HitRegion>? Tapped;
    public event EventHandler? LongPressed;

    public BoardView(Context context) : base(context)
    {
        _gestures = new GestureDetector(context, new Listener(this));
    }

    public void ShowDashboard(Dashboard dashboard, int viewIndex, Func<string, EntityState?> states, string? status, RenderData data)
    {
        _data = data;
        if (viewIndex != _viewIndex) _page = 0; // a different view starts on its first page
        _dashboard = dashboard;
        _viewIndex = viewIndex;
        _states = states;
        _status = status;
        _message = null;
        Invalidate();
    }

    public void ShowMessage(string title, string text)
    {
        _message = (title, text);
        _hits = [];
        Invalidate();
    }

    /// <summary>Layout units per pixel: 2 on the Supernote (300 ppi), derived from the screen density elsewhere.</summary>
    private float Scale
    {
        get
        {
            var dpi = Resources?.DisplayMetrics?.Xdpi ?? 300;
            return Math.Clamp(dpi / 150f, 1f, 4f);
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var info = e.Info;
        if (_message is { } m || _dashboard is null)
        {
            var (title, text) = _message ?? ("SuperHA", "");
            DashboardRenderer.RenderMessage(e.Surface.Canvas, info.Width, info.Height, Scale, title, text);
            _hits = [];
            return;
        }

        var result = DashboardRenderer.Render(e.Surface.Canvas, info.Width, info.Height, Scale, _dashboard,
            new RenderOptions(_viewIndex, DateTimeOffset.Now, _status, Page: _page, Data: _data), _states);
        _hits = result.Hits;
        _page = result.Page;
        _pageCount = result.PageCount;
    }

    /// <summary>Next (+1) or previous (-1) page. Swipes and the pager's arrows both end up here.</summary>
    private void TurnPage(int delta)
    {
        var page = Math.Clamp(_page + delta, 0, _pageCount - 1);
        if (page == _page) return;
        _page = page;
        Invalidate();
    }

    public override bool OnTouchEvent(MotionEvent? e) => e is not null && _gestures.OnTouchEvent(e) || base.OnTouchEvent(e);

    private sealed class Listener(BoardView view) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) => true;

        public override bool OnSingleTapUp(MotionEvent e)
        {
            // Later regions are drawn on top (e.g. a tile inside a grid), so they win.
            var hit = view._hits.LastOrDefault(h => h.Rect.Contains(e.GetX(), e.GetY()));
            switch (hit?.Action)
            {
                case null: return false;
                case TapAction.PageNext: view.TurnPage(+1); break;
                case TapAction.PagePrevious: view.TurnPage(-1); break;
                default: view.Tapped?.Invoke(view, hit); break;
            }
            return true;
        }

        /// <summary>Swipe up or left for the next page, down or right for the previous one.</summary>
        public override bool OnFling(MotionEvent? e1, MotionEvent e2, float velocityX, float velocityY)
        {
            if (e1 is null) return false;
            var dx = e2.GetX() - e1.GetX();
            var dy = e2.GetY() - e1.GetY();
            var minDistance = 60 * (view.Resources?.DisplayMetrics?.Density ?? 2);
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < minDistance) return false;
            var forward = Math.Abs(dy) > Math.Abs(dx) ? dy < 0 : dx < 0;
            view.TurnPage(forward ? +1 : -1);
            return true;
        }

        public override void OnLongPress(MotionEvent e) => view.LongPressed?.Invoke(view, EventArgs.Empty);
    }
}
