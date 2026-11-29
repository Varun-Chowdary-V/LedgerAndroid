using System.IO.Compression;
using LedgerAndroid.Src.Models;
#if ANDROID
using Android.Graphics;
using AndroidExif = Android.Media.ExifInterface;
#elif WINDOWS
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
#endif

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// Compresses uploaded bill/GRN/PO/receipt images (native resize + JPEG optimization + GZip envelope)
/// before storing locally or uploading to Google Drive, and decompresses only on explicit Open Image request.
/// </summary>
public static class BillImageCompressionHelper
{
    public const long MaxInputBytes = 25 * 1024 * 1024;
    private const long MaxDecompressedBytes = 16 * 1024 * 1024;
    private const int MaxDimensionPx = 1400;
    private const int JpegQualityPercent = 72;

    public static async Task<StagedBillImage> CompressImageAsync(
        Stream sourceStream,
        string originalFileName,
        string category,
        CancellationToken ct = default)
    {
        if (sourceStream == null)
            throw new ArgumentNullException(nameof(sourceStream));

        using var inputCopy = new MemoryStream();
        await sourceStream.CopyToAsync(inputCopy, ct);
        var rawBytes = inputCopy.ToArray();

        if (rawBytes.Length == 0)
            throw new InvalidOperationException("Selected image file is empty.");
        if (rawBytes.Length > MaxInputBytes)
            throw new InvalidOperationException("Image file is too large (max 25 MB).");

        var (encodedBytes, contentType, extension) = await EncodeOptimalJpegAsync(rawBytes, originalFileName, ct);
        var gzipped = await Task.Run(() => WrapCompressedGzip(encodedBytes), ct);

        var safeStem = SanitizeFileStem(System.IO.Path.GetFileNameWithoutExtension(originalFileName));
        if (string.IsNullOrWhiteSpace(safeStem))
            safeStem = "bill_image";

        return new StagedBillImage
        {
            LocalId = Guid.NewGuid().ToString("N"),
            FileName = $"{safeStem}{extension}",
            ContentType = contentType,
            Category = string.IsNullOrWhiteSpace(category) ? BillImageCategory.Sale : category,
            OriginalBytes = rawBytes.Length,
            CompressedBytes = gzipped.Length,
            CompressedPayload = gzipped
        };
    }

    public static byte[] WrapCompressedGzip(byte[] payload)
    {
        using var outMs = new MemoryStream();
        using (var gz = new GZipStream(outMs, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gz.Write(payload, 0, payload.Length);
        }
        return outMs.ToArray();
    }

    public static byte[] DecompressImage(byte[] compressedBytes)
    {
        if (compressedBytes == null || compressedBytes.Length == 0)
            return Array.Empty<byte>();

        // Detect GZip magic bytes (0x1F, 0x8B)
        if (compressedBytes.Length >= 2 && compressedBytes[0] == 0x1F && compressedBytes[1] == 0x8B)
        {
            using var inMs = new MemoryStream(compressedBytes, writable: false);
            using var gz = new GZipStream(inMs, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            var buffer = new byte[16384];
            long total = 0;
            int read;
            while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxDecompressedBytes)
                    throw new InvalidDataException("Decompressed image exceeds safe size limit.");
                outMs.Write(buffer, 0, read);
            }
            if (outMs.Length == 0)
                throw new InvalidDataException("Compressed image payload is empty or truncated.");
            return outMs.ToArray();
        }

        return compressedBytes;
    }

    private static async Task<(byte[] Bytes, string ContentType, string Extension)> EncodeOptimalJpegAsync(
        byte[] rawBytes,
        string originalFileName,
        CancellationToken ct)
    {
        try
        {
#if ANDROID
            var reencoded = await Task.Run(() => ReencodeAndroidJpeg(rawBytes), ct);
            if (reencoded is { Length: > 0 } && (reencoded.Length < rawBytes.Length || !IsJpeg(rawBytes)))
                return (reencoded, "image/jpeg", ".jpg");
#elif WINDOWS
            var reencoded = await ReencodeWindowsJpegAsync(rawBytes);
            if (reencoded is { Length: > 0 } && (reencoded.Length < rawBytes.Length || !IsJpeg(rawBytes)))
                return (reencoded, "image/jpeg", ".jpg");
#endif
        }
        catch (Exception ex)
        {
            Logger.Warning($"Native image resize fallback triggered: {ex.Message}");
        }

        var ext = System.IO.Path.GetExtension(originalFileName)?.ToLowerInvariant() ?? ".jpg";
        if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp")
            ext = ".jpg";
        var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
        return (rawBytes, mime, ext);
    }

#if ANDROID
    private static byte[]? ReencodeAndroidJpeg(byte[] rawBytes)
    {
        int exifOrientation = 1;
        string? tempPath = null;
        try
        {
            tempPath = System.IO.Path.Combine(FileSystem.CacheDirectory, $"exif_{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(tempPath, rawBytes);
            using var exif = new AndroidExif(tempPath);
            exifOrientation = exif.GetAttributeInt(AndroidExif.TagOrientation, 1);
        }
        catch
        {
            exifOrientation = 1;
        }
        finally
        {
            if (tempPath != null && File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }

        var boundsOpts = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(rawBytes, 0, rawBytes.Length, boundsOpts);
        if (boundsOpts.OutWidth <= 0 || boundsOpts.OutHeight <= 0)
            return null;

        int sampleSize = 1;
        int longest = Math.Max(boundsOpts.OutWidth, boundsOpts.OutHeight);
        while (longest / sampleSize > MaxDimensionPx * 2)
            sampleSize *= 2;

        var decodeOpts = new BitmapFactory.Options
        {
            InSampleSize = sampleSize,
            InPreferredConfig = Bitmap.Config.Argb8888
        };

        using var decoded = BitmapFactory.DecodeByteArray(rawBytes, 0, rawBytes.Length, decodeOpts);
        if (decoded == null)
            return null;

        int w = decoded.Width;
        int h = decoded.Height;
        int deg = exifOrientation switch
        {
            3 => 180,
            6 => 90,
            8 => 270,
            _ => 0
        };

        float scale = Math.Max(w, h) > MaxDimensionPx
            ? MaxDimensionPx / (float)Math.Max(w, h)
            : 1f;

        using var matrix = new Matrix();
        if (scale < 1f)
            matrix.PostScale(scale, scale);
        if (deg != 0)
            matrix.PostRotate(deg);

        Bitmap? working = null;
        try
        {
            if (deg != 0 || scale < 1f)
                working = Bitmap.CreateBitmap(decoded, 0, 0, w, h, matrix, true);

            var target = working ?? decoded;
            using var outMs = new MemoryStream();
            if (!target.Compress(Bitmap.CompressFormat.Jpeg!, JpegQualityPercent, outMs))
                return null;

            return outMs.ToArray();
        }
        finally
        {
            working?.Recycle();
            working?.Dispose();
        }
    }
#elif WINDOWS
    private static async Task<byte[]?> ReencodeWindowsJpegAsync(byte[] rawBytes)
    {
        using var inRas = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(inRas.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(rawBytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        inRas.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(inRas);
        uint origW = decoder.PixelWidth;
        uint origH = decoder.PixelHeight;
        if (origW == 0 || origH == 0)
            return null;

        uint targetW = origW;
        uint targetH = origH;
        if (origW > MaxDimensionPx || origH > MaxDimensionPx)
        {
            if (origW >= origH)
            {
                targetW = MaxDimensionPx;
                targetH = Math.Max(1u, (uint)Math.Round(origH * (double)MaxDimensionPx / origW));
            }
            else
            {
                targetH = MaxDimensionPx;
                targetW = Math.Max(1u, (uint)Math.Round(origW * (double)MaxDimensionPx / origH));
            }
        }

        var transform = new BitmapTransform
        {
            ScaledWidth = targetW,
            ScaledHeight = targetH,
            InterpolationMode = BitmapInterpolationMode.Fant
        };

        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);

        var pixels = pixelData.DetachPixelData();
        bool swapsAxes = decoder.OrientedPixelWidth != decoder.PixelWidth;
        uint finalW = swapsAxes ? targetH : targetW;
        uint finalH = swapsAxes ? targetW : targetH;

        using var outRas = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet();
        props.Add("ImageQuality", new BitmapTypedValue(JpegQualityPercent / 100f, PropertyType.Single));
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outRas, props);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            finalW,
            finalH,
            96,
            96,
            pixels);
        await encoder.FlushAsync();

        outRas.Seek(0);
        var outBytes = new byte[outRas.Size];
        using (var reader = new DataReader(outRas.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)outBytes.Length);
            reader.ReadBytes(outBytes);
        }

        return outBytes;
    }
#endif

    private static bool IsJpeg(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static string SanitizeFileStem(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        Span<char> buf = stackalloc char[Math.Min(raw.Length, 48)];
        int len = 0;
        foreach (var ch in raw)
        {
            if (len >= buf.Length)
                break;
            buf[len++] = char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_';
        }
        return new string(buf[..len]).Trim('_');
    }
}
