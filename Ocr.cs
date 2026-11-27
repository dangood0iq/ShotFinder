using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace ShotFinder
{
    sealed class OcrUnavailable : Exception {}

    sealed class PhotoReader
    {
        const int MaxSide = 4000;
        readonly OcrEngine[] engines;
        public readonly string Languages;

        public PhotoReader()
        {
            var available = OcrEngine.AvailableRecognizerLanguages;
            var selected = new List<Language>();
            foreach (string code in new[] { "ru", "en" })
            {
                var language = available.FirstOrDefault(item => item.LanguageTag.Equals(code, StringComparison.OrdinalIgnoreCase) ||
                    item.LanguageTag.StartsWith(code + "-", StringComparison.OrdinalIgnoreCase));
                if (language != null) selected.Add(language);
            }
            var active = selected.Select(OcrEngine.TryCreateFromLanguage).ToArray();
            if (active.Length == 0 || active.Any(engine => engine == null))
                throw new OcrUnavailable();
            engines = active;
            Languages = string.Join(", ", selected.Select(language => language.LanguageTag));
        }

        public async Task<string[]> Read(string path, CancellationToken stop)
        {
            var file = await Complete(StorageFile.GetFileFromPathAsync(path), stop);
            using (var stream = await Complete(file.OpenReadAsync(), stop))
            {
                var decoder = await Complete(BitmapDecoder.CreateAsync(stream), stop);
                uint width = decoder.OrientedPixelWidth, height = decoder.OrientedPixelHeight;
                if (width == 0 || height == 0) return new string[0];
                double ratio = Math.Min(1, (double)Math.Min(MaxSide, OcrEngine.MaxImageDimension) / Math.Max(width, height));
                var transform = new BitmapTransform();
                if (ratio < 1)
                {
                    // Scaled dimensions refer to the image before applying EXIF orientation.
                    transform.ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * ratio);
                    transform.ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * ratio);
                }
                using (var bitmap = await Complete(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Ignore, transform, ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage), stop))
                {
                    var results = new List<string>();
                    foreach (OcrEngine engine in engines)
                    {
                        stop.ThrowIfCancellationRequested();
                        var result = await Complete(engine.RecognizeAsync(bitmap), stop);
                        if (!string.IsNullOrWhiteSpace(result.Text)) results.Add(result.Text);
                    }
                    return results.Distinct().ToArray();
                }
            }
        }

        static Task<T> Complete<T>(IAsyncOperation<T> pending, CancellationToken stop)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.Completed = (operation, status) =>
            {
                if (status == AsyncStatus.Canceled) { completion.SetCanceled(); return; }
                try
                {
                    var result = operation.GetResults();
                    if (stop.IsCancellationRequested)
                    {
                        var disposable = result as IDisposable;
                        if (disposable != null) disposable.Dispose();
                        completion.SetCanceled();
                    }
                    else completion.SetResult(result);
                }
                catch (Exception error) { completion.SetException(error); }
            };
            return completion.Task;
        }
    }
}
