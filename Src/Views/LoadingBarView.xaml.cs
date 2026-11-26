namespace LedgerAndroid.Src.Views;

public partial class LoadingBarView : ContentView
{
    private const string SlideAnimationKey = "LoadingSlide";
    private const string PulseAnimationKey = "LoadingPulse";
    private bool _isAnimating;

    public static readonly BindableProperty IsLoadingProperty = BindableProperty.Create(
        nameof(IsLoading),
        typeof(bool),
        typeof(LoadingBarView),
        false,
        propertyChanged: OnIsLoadingChanged);

    public static readonly BindableProperty LoadingTextProperty = BindableProperty.Create(
        nameof(LoadingText),
        typeof(string),
        typeof(LoadingBarView),
        "Loading...",
        propertyChanged: OnLoadingTextChanged);

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public string LoadingText
    {
        get => (string)GetValue(LoadingTextProperty);
        set => SetValue(LoadingTextProperty, value);
    }

    public LoadingBarView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (IsLoading)
            StartLoopAnimations();
    }

    private static void OnLoadingTextChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is LoadingBarView view)
            view.StatusLabel.Text = newValue as string ?? "Loading...";
    }

    private static void OnIsLoadingChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is LoadingBarView view && newValue is bool isLoading)
            _ = view.SetLoadingStateAsync(isLoading);
    }

    private void TrackGrid_SizeChanged(object? sender, EventArgs e)
    {
        if (IsLoading)
            StartLoopAnimations();
    }

    private async Task SetLoadingStateAsync(bool isLoading)
    {
        if (isLoading)
        {
            this.AbortAnimation("LoadingVisibility");
            IsVisible = true;
            TranslationY = -6;
            StartLoopAnimations();
            await Task.WhenAll(
                this.FadeToAsync(1.0, 180, Easing.CubicOut),
                this.TranslateToAsync(0, 0, 180, Easing.CubicOut));
        }
        else
        {
            await this.FadeToAsync(0.0, 180, Easing.CubicIn);
            StopLoopAnimations();
            if (!IsLoading)
                IsVisible = false;
        }
    }

    private void StartLoopAnimations()
    {
        if (_isAnimating || TrackGrid.Width <= 0)
            return;

        _isAnimating = true;
        var barWidth = Math.Max(72, TrackGrid.Width * 0.34);
        IndicatorBar.WidthRequest = barWidth;
        var travel = Math.Max(0, TrackGrid.Width - barWidth);

        var slide = new Animation
        {
            { 0.0, 0.5, new Animation(v => IndicatorBar.TranslationX = v, 0, travel, Easing.SinInOut) },
            { 0.5, 1.0, new Animation(v => IndicatorBar.TranslationX = v, travel, 0, Easing.SinInOut) }
        };
        slide.Commit(this, SlideAnimationKey, length: 1200, repeat: () => _isAnimating && IsLoading);

        var pulse = new Animation
        {
            { 0.0, 0.5, new Animation(v => PulseDot.Opacity = v, 0.3, 1.0, Easing.SinInOut) },
            { 0.5, 1.0, new Animation(v => PulseDot.Opacity = v, 1.0, 0.3, Easing.SinInOut) },
            { 0.0, 0.5, new Animation(v => PulseDot.Scale = v, 0.85, 1.25, Easing.SinInOut) },
            { 0.5, 1.0, new Animation(v => PulseDot.Scale = v, 1.25, 0.85, Easing.SinInOut) }
        };
        pulse.Commit(this, PulseAnimationKey, length: 900, repeat: () => _isAnimating && IsLoading);
    }

    private void StopLoopAnimations()
    {
        _isAnimating = false;
        this.AbortAnimation(SlideAnimationKey);
        this.AbortAnimation(PulseAnimationKey);
        IndicatorBar.TranslationX = 0;
        PulseDot.Opacity = 1.0;
        PulseDot.Scale = 1.0;
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        StopLoopAnimations();
    }
}