using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ShotFinder
{
    static class Tests
    {
        static int passed;

        static void Assert(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            passed++;
        }

        static bool WaitUntil(Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(18))
            {
                Application.DoEvents();
                if (condition()) return true;
                Thread.Sleep(20);
            }
            return condition();
        }

        static void WriteImage(string path, string text, bool dark)
        {
            using (var bitmap = new Bitmap(960, 260))
            using (var canvas = Graphics.FromImage(bitmap))
            using (var font = new Font("Segoe UI", 42, FontStyle.Bold))
            {
                canvas.Clear(dark ? Color.FromArgb(28, 30, 35) : Color.White);
                canvas.DrawString(text, font, dark ? Brushes.White : Brushes.Black, 40, 55);
                bitmap.Save(path, path.EndsWith(".jpg") ? ImageFormat.Jpeg : ImageFormat.Png);
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-" + Guid.NewGuid().ToString("N"));
            var images = Path.Combine(temp, "Screenshots");
            string screenshots = args.Length == 1 ? args[0] : null;
            Directory.CreateDirectory(images);
            Library.DataFile = Path.Combine(temp, "state", "library.json");
            try
            {
                Application.EnableVisualStyles();
                string one = Path.Combine(images, "IMG_001.png"), two = Path.Combine(images, "IMG_002.jpg"),
                    three = Path.Combine(images, "IMG_003.png");
                WriteImage(one, "Доступ запрещён", false);
                WriteImage(two, "Access denied", true);
                var engine = new PhotoReader();
                var recognized = Task.Run(() => engine.Read(one, CancellationToken.None)).GetAwaiter().GetResult();
                Assert(recognized.Any(text => text.IndexOf("Доступ", StringComparison.OrdinalIgnoreCase) >= 0),
                    "Read text with the real OCR engine");
                var setup = new Library { Folder = images };
                setup.Save();
                using (var app = new App())
                {
                    app.Show();
                    var controls = Descendants(app).ToList();
                    var search = controls.OfType<TextBox>().Single(box => !box.ReadOnly);
                    var photos = controls.OfType<ListBox>().Single();
                    var preview = controls.OfType<PictureBox>().Single();
                    var language = controls.OfType<Button>().Single(button => button.Text == "English");
                    search.Text = "доступ запрещён";
                    Assert(WaitUntil(() => photos.Items.Count == 1), "Recognize Russian PNG added before launch");
                    Assert(preview.Image != null, "Preview selected match");
                    if (screenshots != null) Capture(app, screenshots, "shotfinder-ru.png");
                    language.PerformClick();
                    Assert(Library.LoadEnglish() && language.Text == "Русский" &&
                        controls.OfType<Button>().Any(button => button.Text == "Open photo"),
                        "Switch to English and save language");
                    search.Text = "access denied";
                    Assert(photos.Items.Count == 1 && photos.Items[0].ToString() == "IMG_002.jpg", "Recognize English dark-theme JPG");
                    if (screenshots != null) Capture(app, screenshots, "shotfinder-en.png");

                    WriteImage(three, "Новый документ", false);
                    search.Text = "новый документ";
                    Assert(WaitUntil(() => photos.Items.Count == 1), "Pick up a new photo while open");
                    File.Delete(three);
                    Assert(WaitUntil(() => photos.Items.Count == 0), "Remove deleted photo from results");
                    app.Close();
                }

                var stored = Library.Load();
                Assert(stored.Photos.Count == 2 && stored.Search("denied access").Count() == 1, "Reload index and match separate words");
                WriteImage(three, "Добавлено после закрытия", true);
                using (var reopened = new App())
                {
                    var controls = Descendants(reopened).ToList();
                    var search = controls.OfType<TextBox>().Single(box => !box.ReadOnly);
                    var photos = controls.OfType<ListBox>().Single();
                    var language = controls.OfType<Button>().Single(button => button.Text == "Русский");
                    Assert(search.AccessibleName == "Search text inside photos", "Restore English at startup");
                    search.Text = "доступ запрещен";
                    Assert(photos.Items.Count == 1, "Search cached results before rescanning");
                    reopened.Show();
                    search.Text = "после закрытия";
                    Assert(WaitUntil(() => photos.Items.Count == 1), "Index a photo added while the app was closed");
                    language.PerformClick();
                    Assert(!Library.LoadEnglish() && language.Text == "English", "Switch back to Russian");
                    reopened.Close();
                }
                File.Delete(three);
                int calls = 0;
                Func<string, CancellationToken, Task<string[]>> fake = (path, token) =>
                { calls++; return Task.FromResult(new[] { "replacement text" }); };
                var unchanged = stored.Refresh(stored.Languages, fake, (a, b) => {}, CancellationToken.None).GetAwaiter().GetResult();
                Assert(calls == 0 && stored.SameAs(unchanged), "Reuse unchanged files");
                WriteImage(two, "Replacement text", false);
                var changed = stored.Refresh(stored.Languages, fake, (a, b) => {}, CancellationToken.None).GetAwaiter().GetResult();
                Assert(calls == 1 && changed.Search("replacement").Single().Photo.Path == two, "Reprocess only changed file");
                string broken = Path.Combine(images, "invalid.png");
                File.WriteAllText(broken, "not a picture");
                var reader = new PhotoReader();
                var withBroken = Task.Run(() => changed.Refresh(reader.Languages, reader.Read,
                    (a, b) => {}, CancellationToken.None)).GetAwaiter().GetResult();
                Assert(withBroken.Photos.Single(photo => photo.Path == broken).Unreadable, "Handle an invalid image");
            }
            finally { Directory.Delete(temp, true); }
            Console.WriteLine("{0} tests passed.", passed);
        }

        static void Capture(App app, string directory, string name)
        {
            Directory.CreateDirectory(directory);
            Application.DoEvents();
            using (var bitmap = new Bitmap(app.Width, app.Height))
            {
                app.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                bitmap.Save(Path.Combine(directory, name), ImageFormat.Png);
            }
        }

        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (Control descendant in Descendants(child)) yield return descendant;
            }
        }
    }
}
