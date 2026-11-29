using System.Runtime.CompilerServices;
#if ANDROID
using Android.Content;
using Android.Util;
using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.Controls.Handlers.Items;
#elif WINDOWS
using Microsoft.Maui.Controls.Handlers.Items;
using WinDependencyObject = Microsoft.UI.Xaml.DependencyObject;
using WinFrameworkElement = Microsoft.UI.Xaml.FrameworkElement;
using WinListViewBase = Microsoft.UI.Xaml.Controls.ListViewBase;
using WinPointerEventArgs = Microsoft.UI.Xaml.Input.PointerRoutedEventArgs;
using WinPointerEventHandler = Microsoft.UI.Xaml.Input.PointerEventHandler;
using WinScrollViewer = Microsoft.UI.Xaml.Controls.ScrollViewer;
using WinUIElement = Microsoft.UI.Xaml.UIElement;
using WinVisualTreeHelper = Microsoft.UI.Xaml.Media.VisualTreeHelper;
#endif

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Configures platform-native scrolling and tactile feedback:
/// Android top rubber-band overscroll bounce, button tap pulse, and calibrated carousel deceleration;
/// Windows eased desktop carousel glide and isolated card-wheel scrolling.
/// </summary>
public static class SmoothScrollHelper
{
#if ANDROID
    private static readonly ConditionalWeakTable<RecyclerView, HorizontalSwipePriorityListener> AttachedListeners = new();
    private static readonly ConditionalWeakTable<Android.Views.View, TopRubberBandTouchHandler> AttachedRubberBand = new();
    private static readonly ConditionalWeakTable<Android.Views.View, object> AttachedButtonPulse = new();
#elif WINDOWS
    private const string WinCarouselAnimKey = "WinUICarouselGlide";
    private static readonly ConditionalWeakTable<WinUIElement, WinPointerEventHandler> AttachedWinWheelHandlers = new();
    private static readonly ConditionalWeakTable<WinScrollViewer, WinWheelScrollState> WinWheelTargets = new();
#endif

    public static void ConfigureAndroidScrollHandlers()
    {
#if ANDROID
        Microsoft.Maui.Handlers.ScrollViewHandler.Mapper.AppendToMapping("SmoothVerticalScroll", (handler, view) =>
        {
            var platformView = handler.PlatformView;
            platformView.OverScrollMode = OverScrollMode.Never;
            platformView.SmoothScrollingEnabled = true;

            if (view.Orientation == ScrollOrientation.Horizontal)
            {
                platformView.HorizontalScrollBarEnabled = false;
                return;
            }

            platformView.VerticalScrollBarEnabled = false;

            if (!AttachedRubberBand.TryGetValue(platformView, out _))
            {
                var rubberBand = new TopRubberBandTouchHandler(platformView);
                AttachedRubberBand.Add(platformView, rubberBand);
            }
        });

        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("AndroidButtonPulse", (handler, view) =>
        {
            var platformButton = handler.PlatformView;
            if (AttachedButtonPulse.TryGetValue(platformButton, out _))
                return;

            AttachedButtonPulse.Add(platformButton, new object());
            AttachButtonPulse(platformButton);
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
#elif WINDOWS
        CollectionViewHandler.Mapper.AppendToMapping("SmoothHorizontalCarousel", (handler, view) =>
        {
            if (view.ItemsLayout is not LinearItemsLayout linear || linear.Orientation != ItemsLayoutOrientation.Horizontal)
                return;

            if (handler.PlatformView is not WinUIElement element || AttachedWinWheelHandlers.TryGetValue(element, out _))
                return;

            var weakCarousel = new WeakReference<CollectionView>(view);
            var weakElement = new WeakReference<WinUIElement>(element);
            WinPointerEventHandler wheelHandler = (_, e) =>
            {
                if (!weakCarousel.TryGetTarget(out var carousel) ||
                    !weakElement.TryGetTarget(out var root))
                    return;

                HandleWindowsCarouselWheel(carousel, root, e);
            };

            AttachedWinWheelHandlers.Add(element, wheelHandler);
            element.AddHandler(WinUIElement.PointerWheelChangedEvent, wheelHandler, handledEventsToo: true);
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
#elif WINDOWS
        if (TrySmoothScrollWindowsCarousel(carousel, index))
            return;
#endif
        carousel.ScrollTo(index, position: ScrollToPosition.Start, animate: true);
    }

    public static void ResetCarouselToStart(CollectionView carousel)
    {
#if ANDROID
        if (carousel.Handler?.PlatformView is RecyclerView recycler &&
            recycler.GetLayoutManager() is LinearLayoutManager layoutManager)
        {
            recycler.StopScroll();
            layoutManager.ScrollToPositionWithOffset(0, 0);
            return;
        }
#elif WINDOWS
        if (carousel.Handler?.PlatformView is WinDependencyObject root)
        {
            var scrollViewer = FindDescendant<WinScrollViewer>(root);
            if (scrollViewer != null)
            {
                carousel.AbortAnimation(WinCarouselAnimKey);
                var state = WinWheelTargets.GetOrCreateValue(scrollViewer);
                state.TargetX = 0;
                state.PendingWheelDelta = 0;
                scrollViewer.ChangeView(0, null, null, disableAnimation: true);
                return;
            }
        }
#endif
        carousel.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
    }

#if WINDOWS
    private static bool TrySmoothScrollWindowsCarousel(CollectionView carousel, int index)
    {
        if (carousel.Handler?.PlatformView is not WinDependencyObject root)
            return false;

        var scrollViewer = FindDescendant<WinScrollViewer>(root);
        if (scrollViewer == null)
            return false;

        var state = WinWheelTargets.GetOrCreateValue(scrollViewer);
        if (scrollViewer.ScrollableWidth <= 0)
        {
            state.TargetX = 0;
            return true;
        }

        var listViewBase = root as WinListViewBase ?? FindDescendant<WinListViewBase>(root);
        double targetX;
        if (listViewBase?.ContainerFromIndex(index) is WinUIElement targetContainer)
        {
            var offset = targetContainer.TransformToVisual(scrollViewer).TransformPoint(new global::Windows.Foundation.Point(0, 0));
            targetX = scrollViewer.HorizontalOffset + offset.X;
        }
        else
        {
            double stride = TryGetWindowsCarouselStride(carousel, root, scrollViewer);
            if (stride <= 0)
                return false;

            targetX = index * stride;
        }

        targetX = Math.Clamp(targetX, 0, scrollViewer.ScrollableWidth);
        state.PendingWheelDelta = 0;
        AnimateWindowsCarouselToOffset(carousel, scrollViewer, state, targetX, durationMs: 750, Easing.CubicInOut);
        return true;
    }

    private static void HandleWindowsCarouselWheel(CollectionView carousel, WinUIElement root, WinPointerEventArgs e)
    {
        if (carousel.ItemsLayout is not LinearItemsLayout linear || linear.Orientation != ItemsLayoutOrientation.Horizontal)
            return;

        var scrollViewer = FindDescendant<WinScrollViewer>(root);
        if (scrollViewer == null || scrollViewer.ScrollableWidth <= 0)
            return;

        // Consume wheel input over horizontal cards so PageScrollView does not scroll the whole window.
        e.Handled = true;

        var props = e.GetCurrentPoint(root).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0)
            return;

        var state = WinWheelTargets.GetOrCreateValue(scrollViewer);
        double currentX = scrollViewer.HorizontalOffset;
        double baseX = carousel.AnimationIsRunning(WinCarouselAnimKey)
            ? Math.Clamp(state.TargetX, 0, scrollViewer.ScrollableWidth)
            : currentX;

        double stride = TryGetWindowsCarouselStride(carousel, root, scrollViewer);
        double targetX;

        if (props.IsHorizontalMouseWheel)
        {
            double step = stride > 0
                ? Math.CopySign(Math.Max(stride * 0.5, Math.Abs(delta) * 1.4), delta)
                : delta * 1.5;
            targetX = baseX + step;
        }
        else
        {
            double intentDelta = -delta;
            if (state.PendingWheelDelta != 0 && Math.Sign(intentDelta) != Math.Sign(state.PendingWheelDelta))
                state.PendingWheelDelta = 0;

            state.PendingWheelDelta += intentDelta;
            int cardSteps;
            if (Math.Abs(state.PendingWheelDelta) >= 120)
            {
                cardSteps = (int)Math.Truncate(state.PendingWheelDelta / 120.0);
                state.PendingWheelDelta -= cardSteps * 120.0;
            }
            else if (Math.Abs(state.PendingWheelDelta) >= 48)
            {
                cardSteps = Math.Sign(state.PendingWheelDelta);
                state.PendingWheelDelta = 0;
            }
            else
            {
                return;
            }

            double stepWidth = stride > 0 ? stride : Math.Max(220, scrollViewer.ViewportWidth * 0.45);
            targetX = baseX + cardSteps * stepWidth;
            if (stride > 0)
                targetX = Math.Round(targetX / stride) * stride;
        }

        targetX = Math.Clamp(targetX, 0, scrollViewer.ScrollableWidth);
        AnimateWindowsCarouselToOffset(carousel, scrollViewer, state, targetX, durationMs: 280, Easing.CubicOut);
    }

    private static double TryGetWindowsCarouselStride(CollectionView carousel, WinDependencyObject root, WinScrollViewer scrollViewer)
    {
        double spacing = (carousel.ItemsLayout as LinearItemsLayout)?.ItemSpacing ?? 0;
        var listViewBase = root as WinListViewBase ?? FindDescendant<WinListViewBase>(root);
        if (listViewBase == null)
            return 0;

        int itemCount = listViewBase.Items?.Count ?? 0;
        int probeLimit = Math.Min(Math.Max(itemCount, 12), 20);
        for (int probe = 0; probe < probeLimit; probe++)
        {
            if (listViewBase.ContainerFromIndex(probe) is WinFrameworkElement realized && realized.ActualWidth > 0)
                return realized.ActualWidth + spacing;
        }

        if (itemCount > 0 && scrollViewer.ExtentWidth > 0)
            return (scrollViewer.ExtentWidth + spacing) / itemCount;

        return 0;
    }

    private static void AnimateWindowsCarouselToOffset(
        CollectionView carousel,
        WinScrollViewer scrollViewer,
        WinWheelScrollState state,
        double targetX,
        uint durationMs,
        Easing easing)
    {
        double startX = scrollViewer.HorizontalOffset;
        state.TargetX = targetX;
        carousel.AbortAnimation(WinCarouselAnimKey);
        if (Math.Abs(targetX - startX) < 1.0)
            return;

        var weakScroll = new WeakReference<WinScrollViewer>(scrollViewer);
        var glide = new Animation(v =>
        {
            if (weakScroll.TryGetTarget(out var sv))
                sv.ChangeView(v, null, null, disableAnimation: true);
        }, startX, targetX, easing);

        glide.Commit(carousel, WinCarouselAnimKey, rate: 16, length: durationMs);
    }

    private sealed class WinWheelScrollState
    {
        public double TargetX;
        public double PendingWheelDelta;
    }

    private static T? FindDescendant<T>(WinDependencyObject root) where T : class
    {
        int count = WinVisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = WinVisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;

            var nested = FindDescendant<T>(child);
            if (nested != null)
                return nested;
        }

        return null;
    }
#endif

#if ANDROID
    private static void AttachButtonPulse(Android.Views.View button)
    {
        var weakBtn = new WeakReference<Android.Views.View>(button);
        button.Touch += (_, args) =>
        {
            args.Handled = false;
            var ev = args.Event;
            if (ev == null || !weakBtn.TryGetTarget(out var target) || target.Handle == nint.Zero || !target.Enabled)
                return;

            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    target.Animate()?.Cancel();
                    target.Animate()?
                        .ScaleX(0.95f)
                        .ScaleY(0.95f)
                        .SetDuration(85)
                        .SetInterpolator(new DecelerateInterpolator())
                        .Start();
                    break;

                case MotionEventActions.Up:
                    target.Animate()?.Cancel();
                    target.Animate()?
                        .ScaleX(1.035f)
                        .ScaleY(1.035f)
                        .SetDuration(110)
                        .SetInterpolator(new DecelerateInterpolator())
                        .WithEndAction(new Java.Lang.Runnable(() =>
                        {
                            try
                            {
                                if (weakBtn.TryGetTarget(out var inner) &&
                                    inner.Handle != nint.Zero &&
                                    inner.IsAttachedToWindow)
                                {
                                    inner.Animate()?
                                        .ScaleX(1f)
                                        .ScaleY(1f)
                                        .SetDuration(130)
                                        .SetInterpolator(new DecelerateInterpolator())
                                        .Start();
                                }
                            }
                            catch (ObjectDisposedException)
                            {
                            }
                        }))
                        .Start();
                    break;

                case MotionEventActions.Cancel:
                    target.Animate()?.Cancel();
                    target.Animate()?
                        .ScaleX(1f)
                        .ScaleY(1f)
                        .SetDuration(110)
                        .SetInterpolator(new DecelerateInterpolator())
                        .Start();
                    break;
            }
        };

        button.ViewDetachedFromWindow += (_, _) =>
        {
            if (weakBtn.TryGetTarget(out var target) && target.Handle != nint.Zero)
            {
                target.Animate()?.Cancel();
                target.ScaleX = 1f;
                target.ScaleY = 1f;
            }
        };
    }

    private sealed class TopRubberBandTouchHandler
    {
        private readonly ViewGroup _scrollView;
        private readonly float _touchSlop;
        private readonly float _maxPullPx;
        private bool _tracking;
        private bool _pullingFromTop;
        private float _startX;
        private float _startY;
        private float _lastRawY;
        private float _rawPull;

        public TopRubberBandTouchHandler(ViewGroup scrollView)
        {
            _scrollView = scrollView;
            var density = scrollView.Context?.Resources?.DisplayMetrics?.Density ?? 2.5f;
            _touchSlop = scrollView.Context is { } ctx ? (ViewConfiguration.Get(ctx)?.ScaledTouchSlop ?? 16) : 16;
            _maxPullPx = 64f * density;

            scrollView.Touch += OnScrollTouch;
            scrollView.ViewDetachedFromWindow += OnDetached;
        }

        private Android.Views.View? GetContentView() =>
            _scrollView.Handle != nint.Zero && _scrollView.ChildCount > 0 ? _scrollView.GetChildAt(0) : null;

        private static bool HasAncestorScrollView(Android.Views.View view)
        {
            var current = view.Parent;
            while (current != null)
            {
                if (current is AndroidX.Core.Widget.NestedScrollView || current is Android.Widget.ScrollView)
                    return true;
                current = current.Parent;
            }
            return false;
        }

        private void OnScrollTouch(object? sender, Android.Views.View.TouchEventArgs e)
        {
            e.Handled = false;
            var ev = e.Event;
            if (ev == null)
                return;

            var content = GetContentView();
            if (content == null)
                return;

            if (HasAncestorScrollView(_scrollView))
            {
                if (_pullingFromTop || content.TranslationY > 0.5f)
                    ResetImmediately(content);
                _tracking = false;
                return;
            }

            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    _tracking = true;
                    _pullingFromTop = false;
                    _startX = ev.RawX;
                    _startY = ev.RawY;
                    _lastRawY = ev.RawY;
                    _rawPull = 0f;
                    break;

                case MotionEventActions.Move:
                    if (!_tracking)
                    {
                        _tracking = true;
                        _startX = ev.RawX;
                        _startY = ev.RawY;
                        _lastRawY = ev.RawY;
                        _rawPull = 0f;
                        break;
                    }

                    var deltaY = ev.RawY - _lastRawY;
                    _lastRawY = ev.RawY;

                    if (_scrollView.ScrollY > 0)
                    {
                        if (_pullingFromTop)
                            ResetImmediately(content);
                        break;
                    }

                    if (!_pullingFromTop)
                    {
                        var totalDy = ev.RawY - _startY;
                        var totalDx = Math.Abs(ev.RawX - _startX);
                        if (totalDy > _touchSlop && totalDy > totalDx)
                        {
                            _pullingFromTop = true;
                            _rawPull = totalDy - _touchSlop;
                        }
                    }
                    else
                    {
                        _rawPull = Math.Max(0f, _rawPull + deltaY);
                    }

                    if (_pullingFromTop)
                    {
                        content.Animate()?.Cancel();
                        var damped = _rawPull > 0f
                            ? _maxPullPx * (1f - MathF.Exp(-_rawPull / (_maxPullPx * 2.2f)))
                            : 0f;
                        content.TranslationY = damped;

                        if (damped <= 0.5f && deltaY < 0f)
                        {
                            content.TranslationY = 0f;
                            _pullingFromTop = false;
                            _rawPull = 0f;
                        }
                    }
                    break;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _tracking = false;
                    _rawPull = 0f;
                    if (_pullingFromTop || content.TranslationY > 0.5f)
                    {
                        _pullingFromTop = false;
                        SpringBack(content);
                    }
                    break;
            }
        }

        private void ResetImmediately(Android.Views.View content)
        {
            _pullingFromTop = false;
            _rawPull = 0f;
            content.Animate()?.Cancel();
            content.TranslationY = 0f;
        }

        private static void SpringBack(Android.Views.View content)
        {
            content.Animate()?.Cancel();
            content.Animate()?
                .TranslationY(0f)
                .SetDuration(280)
                .SetInterpolator(new DecelerateInterpolator(2.2f))
                .Start();
        }

        private void OnDetached(object? sender, Android.Views.View.ViewDetachedFromWindowEventArgs e)
        {
            _tracking = false;
            var content = GetContentView();
            if (content != null)
                ResetImmediately(content);
        }
    }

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
        private bool _axisLocked;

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
                    _axisLocked = false;
                    // Briefly keep parent ScrollView from stealing early horizontal/diagonal swipes on cards.
                    rv.Parent?.RequestDisallowInterceptTouchEvent(true);
                    break;

                case MotionEventActions.Move:
                    if (!_axisLocked)
                    {
                        var dx = Math.Abs(e.GetX() - _downX);
                        var dy = Math.Abs(e.GetY() - _downY);
                        if (dx > _touchSlop * 0.45f && dx >= dy * 0.7f)
                        {
                            _axisLocked = true;
                            rv.Parent?.RequestDisallowInterceptTouchEvent(true);
                        }
                        else if (dy > _touchSlop * 1.2f && dy > dx * 1.35f)
                        {
                            _axisLocked = true;
                            rv.Parent?.RequestDisallowInterceptTouchEvent(false);
                        }
                    }
                    break;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _axisLocked = false;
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