using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ShotFinder
{
    public sealed class Photo
    {
        public string Path;
        public long Modified, Bytes;
        public string[] Text;
        public bool Unreadable;
        public int Attempts;
    }

    public sealed class Library
    {
        static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" };
        static readonly Regex Whitespace = new Regex(@"\s+");
        public string Folder = "", Languages = "";
        public List<Photo> Photos = new List<Photo>();
        internal static string DataFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShotFinder", "library.json");

        internal static bool LoadEnglish()
        {
            try { return File.ReadAllText(Path.Combine(Path.GetDirectoryName(DataFile), "language.txt")) == "en"; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void SaveEnglish(bool english)
        {
            string directory = Path.GetDirectoryName(DataFile);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "language.txt"), english ? "en" : "ru");
        }

        static JavaScriptSerializer Serializer()
        { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        internal static Library Load()
        {
            return File.Exists(DataFile)
                ? Serializer().Deserialize<Library>(File.ReadAllText(DataFile)) ?? new Library()
                : new Library();
        }

        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DataFile));
            string temp = DataFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Serializer().Serialize(this));
                if (File.Exists(DataFile)) File.Replace(temp, DataFile, null);
                else File.Move(temp, DataFile);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal async Task<Library> Refresh(string languages, Func<string, CancellationToken, Task<string[]>> recognize,
            Action<int, int> progress, CancellationToken stop)
        {
            var files = new DirectoryInfo(Folder).GetFiles()
                .Where(file => Extensions.Contains(file.Extension) &&
                    (file.Attributes & FileAttributes.ReparsePoint) == 0).ToArray();
            var existing = Languages == languages
                ? Photos.ToDictionary(photo => photo.Path, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, Photo>(StringComparer.OrdinalIgnoreCase);
            var next = new Library { Folder = Folder, Languages = languages };
            int done = 0;
            foreach (FileInfo file in files)
            {
                stop.ThrowIfCancellationRequested();
                long modified = file.LastWriteTimeUtc.Ticks, bytes = file.Length;
                Photo old;
                bool unchanged = existing.TryGetValue(file.FullName, out old) &&
                    old.Modified == modified && old.Bytes == bytes;
                if (unchanged && (!old.Unreadable || old.Attempts >= 3)) next.Photos.Add(old);
                else
                {
                    var photo = new Photo { Path = file.FullName, Bytes = bytes, Modified = modified };
                    progress(done, files.Length);
                    try { photo.Text = await recognize(file.FullName, stop); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception)
                    {
                        photo.Text = new string[0];
                        photo.Unreadable = true;
                        photo.Attempts = unchanged ? old.Attempts + 1 : 1;
                    }
                    next.Photos.Add(photo);
                }
                done++;
            }
            return next;
        }

        internal bool SameAs(Library next)
        {
            return next.Folder == Folder && next.Languages == Languages &&
                new HashSet<Photo>(Photos).SetEquals(next.Photos);
        }

        static string Normalize(string text) { return Whitespace.Replace(text.Trim(), " "); }
        static string SearchKey(string text) { return text.Replace('ё', 'е').Replace('Ё', 'Е'); }

        internal IEnumerable<Hit> Search(string query)
        {
            string phrase = SearchKey(Normalize(query));
            string[] words = phrase.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<Hit>();
            foreach (Photo photo in Photos)
            {
                if (phrase.Length == 0)
                {
                    hits.Add(new Hit(photo, photo.Text.FirstOrDefault() ?? "", 0));
                    continue;
                }
                Hit best = null;
                foreach (string result in photo.Text)
                {
                    string text = Normalize(result);
                    string key = SearchKey(text);
                    int exact = key.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                    if (exact >= 0) { best = new Hit(photo, text, 2); break; }
                    if (best == null && words.All(word => key.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))
                        best = new Hit(photo, text, 1);
                }
                if (best != null) hits.Add(best);
            }
            return hits.OrderByDescending(hit => hit.Rank).ThenByDescending(hit => hit.Photo.Modified);
        }
    }

    sealed class Hit
    {
        public readonly Photo Photo;
        public readonly string Text;
        internal readonly int Rank;
        public Hit(Photo photo, string text, int rank) { Photo = photo; Text = text; Rank = rank; }
        public override string ToString() { return Path.GetFileName(Photo.Path); }
    }
}
