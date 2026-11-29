using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

public partial class BillImageUploadView : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title),
        typeof(string),
        typeof(BillImageUploadView),
        "Bill / Receipt Image (Compressed)");

    public static readonly BindableProperty SubtitleProperty = BindableProperty.Create(
        nameof(Subtitle),
        typeof(string),
        typeof(BillImageUploadView),
        "Optional · Automatically resized & compressed before upload");

    public static readonly BindableProperty CategoryProperty = BindableProperty.Create(
        nameof(Category),
        typeof(string),
        typeof(BillImageUploadView),
        BillImageCategory.Sale);

    public static readonly BindableProperty StagedImagesProperty = BindableProperty.Create(
        nameof(StagedImages),
        typeof(ObservableCollection<StagedBillImage>),
        typeof(BillImageUploadView),
        defaultValue: null,
        propertyChanged: OnStagedImagesPropertyChanged);

    private bool _isCompressing;
    private string? _statusText;
    private INotifyCollectionChanged? _subscribedCollection;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public string Category
    {
        get => (string)GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public ObservableCollection<StagedBillImage> StagedImages
    {
        get
        {
            var current = (ObservableCollection<StagedBillImage>?)GetValue(StagedImagesProperty);
            if (current == null)
            {
                current = new ObservableCollection<StagedBillImage>();
                SetValue(StagedImagesProperty, current);
            }
            return current;
        }
        set => SetValue(StagedImagesProperty, value);
    }

    public bool ShowCameraButton => OperatingSystem.IsAndroid() && MediaPicker.Default.IsCaptureSupported;

    public bool IsCompressing
    {
        get => _isCompressing;
        private set
        {
            if (_isCompressing == value) return;
            _isCompressing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotCompressing));
        }
    }

    public bool IsNotCompressing => !_isCompressing;

    public string? StatusText
    {
        get => _statusText;
        private set
        {
            if (_statusText == value) return;
            _statusText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatusText));
        }
    }

    public bool HasStatusText => !string.IsNullOrWhiteSpace(_statusText);
    public bool HasStagedImages => StagedImages.Count > 0;
    public string StagedCountBadge => $"{StagedImages.Count} ready";

    public ICommand RemoveStagedCommand { get; }

    public BillImageUploadView()
    {
        RemoveStagedCommand = new Command<StagedBillImage>(img =>
        {
            if (img != null)
                StagedImages.Remove(img);
        });

        InitializeComponent();
        if (!ShowCameraButton)
        {
            ButtonsGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(UploadButton, 0);
        }
        SubscribeCollection(StagedImages);
    }

    private static void OnStagedImagesPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not BillImageUploadView view)
            return;

        view.SubscribeCollection(newValue as ObservableCollection<StagedBillImage>);
        view.RaiseStagedCountProperties();
    }

    private void SubscribeCollection(ObservableCollection<StagedBillImage>? collection)
    {
        if (_subscribedCollection != null)
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;

        _subscribedCollection = collection;
        if (_subscribedCollection != null)
            _subscribedCollection.CollectionChanged += OnCollectionChanged;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RaiseStagedCountProperties();

    private void RaiseStagedCountProperties()
    {
        OnPropertyChanged(nameof(HasStagedImages));
        OnPropertyChanged(nameof(StagedCountBadge));
    }

    private async void OnCapturePhotoClicked(object? sender, EventArgs e)
    {
        if (IsCompressing)
            return;

        StatusText = null;
        try
        {
            var camStatus = await Permissions.CheckStatusAsync<Permissions.Camera>();
            if (camStatus != PermissionStatus.Granted)
                camStatus = await Permissions.RequestAsync<Permissions.Camera>();

            if (camStatus != PermissionStatus.Granted)
            {
                StatusText = "Camera permission is required to capture bill photos.";
                return;
            }

            var photo = await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                Title = "Capture bill or receipt photo"
            });

            if (photo != null)
                await CompressAndStageAsync(photo);
        }
        catch (Exception ex)
        {
            StatusText = $"Camera capture failed: {ex.Message}";
            Logger.Warning($"CapturePhotoAsync error: {ex.Message}");
        }
    }

    private async void OnPickImageClicked(object? sender, EventArgs e)
    {
        if (IsCompressing)
            return;

        StatusText = null;
        try
        {
            var pickResult = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select bill, PO, GRN, or receipt image",
                FileTypes = FilePickerFileType.Images
            });

            if (pickResult != null)
                await CompressAndStageAsync(pickResult);
        }
        catch (Exception ex)
        {
            StatusText = $"Could not open image: {ex.Message}";
            Logger.Warning($"PickImage error: {ex.Message}");
        }
    }

    private async Task CompressAndStageAsync(FileResult file)
    {
        IsCompressing = true;
        try
        {
            await using var stream = await file.OpenReadAsync();
            var staged = await BillImageCompressionHelper.CompressImageAsync(
                stream,
                string.IsNullOrWhiteSpace(file.FileName) ? "bill_image.jpg" : file.FileName,
                Category);

            StagedImages.Add(staged);
        }
        catch (Exception ex)
        {
            StatusText = $"Image compression failed: {ex.Message}";
            Logger.Warning($"CompressAndStageAsync error: {ex.Message}");
        }
        finally
        {
            IsCompressing = false;
        }
    }
}
