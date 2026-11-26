#if ANDROID
using System.Runtime.CompilerServices;
using Android.Content;
using Android.Util;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.Controls.Handlers.Items;
#endif

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Configures platform-native smooth scrolling behavior: prevents vertical top overscroll empty gaps
/// and enables conflict-free horizontal swipe + calibrated card-by-card deceleration on carousels.
/// </summary>
public static class SmoothScrollHelper
{
#if ANDROID
    private static readonly ConditionalWeakTable<RecyclerView, HorizontalSwipePriorityListener> AttachedListeners = new();
#endif

    public static void ConfigureAndroidScrollHandlers()
    {
#if ANDROID
        Microsoft.Maui.Handlers.ScrollViewHandler.Mapper.AppendToMapping("SmoothVerticalScroll", (handler, view) =>
        {
            // Prevent Android 12+ rubber-band stretch from pulling content down and leaving an empty top gap.
            handler.PlatformView.OverScrollMode = OverScrollMode.Never;
            handler.PlatformView.SmoothScrollingEnabled = true;

            if (view.Orientation == ScrollOrientation.Horizontal)
                handler.PlatformView.HorizontalScrollBarEnabled = false;
            else
                handler.PlatformView.VerticalScrollBarEnabled = false;
        });

        CollectionViewHandler.Mapper.AppendToMapping("SmoothHorizontalCarousel", (handler, view) =>
        {
            if (view.ItemsLayout is not LinearItemsLayout linear || linear.Orientation != ItemsLayoutOrientation.Horizontal)
                return;

            var recycler = handler.PlatformView;
            recycler.OverScrollMode = OverScrollMode.Never;
            recycler.NestedScrollingEnabled = false;
            recycler.SetItemViewCacheSize(12);

            if (!AttachedListeners.TryGetValue(recycler, out _))
            {
                var slop = recycler.Context is { } ctx ? (ViewConfiguration.Get(ctx)?.ScaledTouchSlop ?? 16) : 16;
                var listener = new HorizontalSwipePriorityListener(slop);
                AttachedListeners.Add(recycler, listener);
                recycler.AddOnItemTouchListener(listener);
            }
        });
#endif
    }

    public static async Task AnimateEntranceAsync(VisualElement? target)
    {
        if (target == null)
            return;

        target.Opacity = 0;
        target.TranslationY = 12;
        await Task.WhenAll(
            target.FadeToAsync(1.0, 240, Easing.CubicOut),
            target.TranslateToAsync(0, 0, 240, Easing.CubicOut));
    }

    public static void SmoothScrollCarouselTo(CollectionView carousel, int index)
    {
#if ANDROID
        if (carousel.Handler?.PlatformView is RecyclerView recycler &&
            recycler.GetLayoutManager() is LinearLayoutManager layoutManager &&
            recycler.Context != null)
        {
            var smoothScroller = new DeceleratingStartSmoothScroller(recycler.Context)
            {
                TargetPosition = index
            };
            layoutManager.StartSmoothScroll(smoothScroller);
            return;
        }
#endif
        carousel.ScrollTo(index, position: ScrollToPosition.Start, animate: true);
    }

#if ANDROID
    private sealed class DeceleratingStartSmoothScroller : LinearSmoothScroller
    {
        public DeceleratingStartSmoothScroller(Context context) : base(context) { }

        protected override int HorizontalSnapPreference => SnapToStart;

        // Slower, silky card-by-card glide speed (~145ms per inch) instead of Android's fast default jump.
        protected override float CalculateSpeedPerPixel(DisplayMetrics? displayMetrics)
        {
            var dpi = displayMetrics is { } dm && (int)dm.DensityDpi > 0 ? (int)dm.DensityDpi : 440;
            return 145f / dpi;
        }
    }

    private sealed class HorizontalSwipePriorityListener : Java.Lang.Object, RecyclerView.IOnItemTouchListener
    {
        private readonly int _touchSlop;
        private float _downX;
        private float _downY;
        private bool _claimedHorizontal;

        public HorizontalSwipePriorityListener(int touchSlop)
        {
            _touchSlop = touchSlop;
        }

        public bool OnInterceptTouchEvent(RecyclerView rv, MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _downX = e.GetX();
                    _downY = e.GetY();
                    _claimedHorizontal = false;
                    break;

                case MotionEventActions.Move:
                    if (!_claimedHorizontal)
                    {
                        var dx = Math.Abs(e.GetX() - _downX);
                        var dy = Math.Abs(e.GetY() - _downY);
                        if (dx > _touchSlop && dx > dy * 0.85f)
                        {
                            _claimedHorizontal = true;
                            rv.Parent?.RequestDisallowInterceptTouchEvent(true);
                        }
                    }
                    break;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _claimedHorizontal = false;
                    rv.Parent?.RequestDisallowInterceptTouchEvent(false);
                    break;
            }

            return false;
        }

        public void OnTouchEvent(RecyclerView rv, MotionEvent e) { }

        public void OnRequestDisallowInterceptTouchEvent(bool disallowIntercept) { }
    }
#endif
}