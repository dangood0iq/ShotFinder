using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ShotFinder
{
    sealed class App : Form
    {
        readonly TextBox query = new TextBox { Dock = DockStyle.Fill };
        readonly Label folder = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly ToolTip folderTip = new ToolTip();
        readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly ListBox results = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        readonly PictureBox preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
        readonly TextBox recognized = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        readonly Button browse = new Button { AutoSize = true };
        readonly Button open = new Button { AutoSize = true };
        readonly Button language = new Button { AutoSize = true };
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer { Interval = 3000 };
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly List<Action> translations = new List<Action>();
        Library library;
        PhotoReader reader;
        bool busy, choosing, closing, updatingResults;
        bool english;
        string statusRu = "", statusEn = "";

        [STAThread]
        static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, @"Local\ShotFinder", out first))
            {
                if (!first) { MessageBox.Show("ShotFinder уже запущен."); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new App());
            }
        }

        internal App()
        {
            english = Library.LoadEnglish();
            Text = "ShotFinder";
            Font = new Font("Segoe UI", 10);
            ClientSize = new Size(900, 590);
            MinimumSize = new Size(670, 455);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(239, 244, 249);
            ForeColor = Color.FromArgb(23, 40, 61);
            var view = new TableLayoutPanel { ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill, Padding = new Padding(16) };
            foreach (int height in new[] { 42, 40, 22, 33 })
                view.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            view.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            view.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            Controls.Add(view);
            view.Controls.Add(new Label { Text = "ShotFinder", Font = new Font("Segoe UI", 21, FontStyle.Bold), AutoSize = true }, 0, 0);
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            folder.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(browse, 0, 0);
            top.Controls.Add(folder, 1, 0);
            top.Controls.Add(language, 2, 0);
            Bind(browse, "Выбрать папку…", "Choose folder…");
            Bind(language, "English", "Русский");
            view.Controls.Add(top, 0, 1);
            var queryLabel = new Label { AutoSize = true };
            Bind(queryLabel, "Поиск по тексту на фото", "Search text inside photos");
            translations.Add(() => query.AccessibleName = queryLabel.Text);
            view.Controls.Add(queryLabel, 0, 2);
            view.Controls.Add(query, 0, 3);

            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            translations.Add(() => results.AccessibleName = T("Найденные фотографии", "Matching photos"));
            content.Controls.Add(results, 0, 0);
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            preview.BackColor = Color.FromArgb(224, 232, 241);
            detail.Controls.Add(preview, 0, 0);
            var recognizedLabel = new Label { AutoSize = true };
            Bind(recognizedLabel, "Распознанный текст", "Recognized text");
            translations.Add(() => recognized.AccessibleName = recognizedLabel.Text);
            detail.Controls.Add(recognizedLabel, 0, 1);
            detail.Controls.Add(recognized, 0, 2);
            detail.Controls.Add(open, 0, 3);
            Bind(open, "Открыть фото", "Open photo");
            content.Controls.Add(detail, 1, 0);
            view.Controls.Add(content, 0, 4);
            view.Controls.Add(status, 0, 5);

            query.TextChanged += (s, e) => ShowResults();
            results.SelectedIndexChanged += (s, e) => { if (!updatingResults) ShowPhoto(); };
            results.DoubleClick += (s, e) => OpenPhoto();
            open.Click += (s, e) => OpenPhoto();
            language.Click += (s, e) => SwitchLanguage();
            browse.Click += async (s, e) => await PickFolder();
            refresh.Tick += async (s, e) => await Scan();
            Shown += async (s, e) => { refresh.Start(); await Scan(); };
            try { library = Library.Load(); }
            catch (Exception) { library = new Library(); SetStatus("Сохранённый индекс недоступен.", "The saved index is unavailable."); }
            RefreshLanguage();
            ShowResults();
        }

        string T(string ru, string en) { return english ? en : ru; }

        void Bind(Control control, string ru, string en)
        {
            translations.Add(() => control.Text = T(ru, en));
        }

        void SetStatus(string ru, string en)
        {
            statusRu = ru;
            statusEn = en;
            status.Text = T(ru, en);
        }

        void RefreshLanguage()
        {
            foreach (Action translate in translations) translate();
            UpdateFolder();
            status.Text = T(statusRu, statusEn);
        }

        void SwitchLanguage()
        {
            english = !english;
            RefreshLanguage();
            ShowPhoto();
            try { Library.SaveEnglish(english); }
            catch (Exception) { SetStatus("Не удалось сохранить язык.", "Could not save the language preference."); }
        }

        async Task PickFolder()
        {
            if (busy) return;
            choosing = true;
            using (var dialog = new FolderBrowserDialog { SelectedPath = library.Folder, ShowNewFolderButton = false })
            {
                DialogResult answer;
                try { answer = dialog.ShowDialog(this); }
                finally { choosing = false; }
                if (answer != DialogResult.OK ||
                    dialog.SelectedPath.Equals(library.Folder, StringComparison.OrdinalIgnoreCase)) return;
                library = new Library { Folder = dialog.SelectedPath };
                try { library.Save(); }
                catch (Exception error) { SetStatus("Не удалось сохранить папку. " + error.Message,
                    "Could not save the folder. " + error.Message); }
                UpdateFolder();
                ShowResults();
            }
            await Scan();
        }

        void UpdateFolder()
        {
            folder.Text = library.Folder.Length == 0 ? T("Папка ещё не выбрана", "No folder selected")
                : new DirectoryInfo(library.Folder).Name;
            folderTip.SetToolTip(folder, library.Folder);
        }

        async Task Scan()
        {
            if (busy || choosing || closing || library.Folder.Length == 0) return;
            busy = true;
            browse.Enabled = false;
            var current = library;
            var progress = new Progress<string>(counts =>
            {
                if (!closing && busy) SetStatus("Распознавание: " + counts, "Reading photo " + counts);
            });
            try
            {
                var next = await Task.Run(async () =>
                {
                    if (reader == null) reader = new PhotoReader();
                    return await current.Refresh(reader.Languages, reader.Read,
                        (done, total) => ((IProgress<string>)progress).Report((done + 1) + " / " + total),
                        stop.Token);
                });
                if (closing) return;
                string warning = "";
                if (!current.SameAs(next))
                {
                    library = next;
                    try { library.Save(); }
                    catch (Exception error) { warning = error.Message; }
                    ShowResults();
                }
                int unreadable = library.Photos.Count(photo => photo.Unreadable);
                SetStatus("Фото: " + library.Photos.Count + " · Языки OCR: " + reader.Languages +
                    (unreadable == 0 ? "" : " · Не удалось прочитать: " + unreadable) +
                    (warning.Length == 0 ? "" : " · Индекс не сохранён: " + warning),
                    "Photos: " + library.Photos.Count + " · OCR languages: " + reader.Languages +
                    (unreadable == 0 ? "" : " · Unreadable: " + unreadable) +
                    (warning.Length == 0 ? "" : " · Index was not saved: " + warning));
            }
            catch (OperationCanceledException) {}
            catch (OcrUnavailable)
            {
                if (!closing) SetStatus("В Windows не найдены модели распознавания русского или английского.",
                    "No Russian or English OCR model is available in Windows.");
            }
            catch (Exception error) { if (!closing) SetStatus("Проверка папки не удалась. " + error.Message,
                "Could not scan the folder. " + error.Message); }
            finally
            {
                busy = false;
                if (!closing) browse.Enabled = true;
            }
        }

        void ShowResults()
        {
            string selected = (results.SelectedItem as Hit) == null ? null : ((Hit)results.SelectedItem).Photo.Path;
            updatingResults = true;
            results.BeginUpdate();
            try
            {
                var hits = library.Search(query.Text).ToArray();
                results.Items.Clear();
                results.Items.AddRange(hits);
                int index = Array.FindIndex(hits, hit => hit.Photo.Path == selected);
                if (hits.Length != 0) results.SelectedIndex = Math.Max(0, index);
            }
            finally { results.EndUpdate(); updatingResults = false; }
            ShowPhoto();
        }

        void ShowPhoto()
        {
            var hit = results.SelectedItem as Hit;
            var old = preview.Image;
            preview.Image = null;
            if (old != null) old.Dispose();
            open.Enabled = hit != null;
            recognized.Text = hit == null ? (query.Text.Trim().Length == 0 ? "" : T("Совпадений нет.", "No matches."))
                : hit.Text.Length != 0 ? hit.Text : hit.Photo.Unreadable
                    ? T("Не удалось распознать файл.", "Could not read the file.") : T("Текст не найден.", "No text found.");
            if (hit == null) return;
            try
            {
                using (var stream = new FileStream(hit.Photo.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var source = Image.FromStream(stream))
                {
                    double scale = Math.Min(1, 1200.0 / Math.Max(source.Width, source.Height));
                    preview.Image = new Bitmap(source, Math.Max(1, (int)(source.Width * scale)),
                        Math.Max(1, (int)(source.Height * scale)));
                }
            }
            catch (Exception) { recognized.AppendText(Environment.NewLine + T("Предпросмотр недоступен.", "Preview unavailable.")); }
        }

        void OpenPhoto()
        {
            var hit = results.SelectedItem as Hit;
            if (hit == null) return;
            try
            {
                using (Process.Start(new ProcessStartInfo(hit.Photo.Path) { UseShellExecute = true })) {}
            }
            catch (Exception error) { SetStatus("Фото не открылось. " + error.Message, "Could not open the photo. " + error.Message); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            stop.Cancel();
            refresh.Dispose();
            folderTip.Dispose();
            if (preview.Image != null) preview.Image.Dispose();
            base.OnFormClosed(e);
        }
    }
}
