using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuestMediaCenter
{
    /// <summary>
    /// The floating library panel: Movies / Music tabs, folder navigation that mirrors your
    /// folders on the laptop, and a paged list (paging works better than scrolling with a laser pointer).
    /// </summary>
    public class LibraryBrowser : MonoBehaviour
    {
        public enum Tab { Movies, Music }

        public event Action<MediaItem> VideoChosen;
        public event Action<List<MediaItem>, int, bool> TracksChosen; // folder tracks, start index, shuffle
        public event Action RefreshRequested;
        public event Action CloseRequested;

        const int RowsPerPage = 9;

        class Entry
        {
            public string label;
            public string folderPath;   // non-null = folder
            public MediaItem item;      // non-null = file
            public Action action;       // non-null = special row (play all / shuffle)
        }

        Tab tab = Tab.Movies;
        MediaItem[] videos = Array.Empty<MediaItem>();
        MediaItem[] tracks = Array.Empty<MediaItem>();
        readonly Dictionary<Tab, string> path = new Dictionary<Tab, string> { { Tab.Movies, "" }, { Tab.Music, "" } };
        readonly List<Entry> entries = new List<Entry>();
        int page;

        TextMeshProUGUI statusText;
        TextMeshProUGUI pathText;
        TextMeshProUGUI pageText;
        Button moviesTab, musicTab, backButton, prevPage, nextPage;
        readonly List<Button> rowButtons = new List<Button>();
        readonly List<TextMeshProUGUI> rowLabels = new List<TextMeshProUGUI>();

        public Canvas Canvas { get; private set; }

        public void Build(Transform parent, Camera cam)
        {
            Canvas = UIFactory.WorldCanvas("Library Panel", parent, new Vector2(1400, 1010), 0.00095f, cam, true);
            var bg = UIFactory.Panel(Canvas.transform, "Background", UIFactory.PanelBg);
            UIFactory.VerticalLayout(bg.gameObject, 28, 12);

            // Header: title + connection status + close
            var header = UIFactory.Row(bg.transform, "Header", 64);
            var title = UIFactory.Label(header, "<b>Media Center</b>", 44, TextAlignmentOptions.MidlineLeft);
            UIFactory.Size(title, 360);
            statusText = UIFactory.Label(header, "Connecting…", 28, TextAlignmentOptions.MidlineRight, UIFactory.DimText);
            UIFactory.Size(statusText, -1, 1);
            UIFactory.Size(UIFactory.Button(header, "Hide", 30, () => CloseRequested?.Invoke()), 130);

            // Tabs
            var tabs = UIFactory.Row(bg.transform, "Tabs", 72);
            moviesTab = UIFactory.Button(tabs, "Movies", 36, () => SetTab(Tab.Movies));
            UIFactory.Size(moviesTab, -1, 1);
            musicTab = UIFactory.Button(tabs, "Music", 36, () => SetTab(Tab.Music));
            UIFactory.Size(musicTab, -1, 1);
            UIFactory.Size(UIFactory.Button(tabs, "Refresh", 30, () => RefreshRequested?.Invoke()), 180);

            // Breadcrumb
            var crumb = UIFactory.Row(bg.transform, "Path", 60);
            backButton = UIFactory.Button(crumb, "< Back", 30, GoUp);
            UIFactory.Size(backButton, 160);
            pathText = UIFactory.Label(crumb, "", 30, TextAlignmentOptions.MidlineLeft, UIFactory.DimText);
            UIFactory.Size(pathText, -1, 1);

            // Rows
            var list = UIFactory.Rect(bg.transform, "List");
            var listLayout = UIFactory.VerticalLayout(list.gameObject, 0, 8);
            listLayout.childForceExpandHeight = false;
            UIFactory.Size(list.gameObject.AddComponent<LayoutElement>(), -1, -1, RowsPerPage * 62 + (RowsPerPage - 1) * 8);
            for (int i = 0; i < RowsPerPage; i++)
            {
                var btn = UIFactory.Button(list, "", 32, null, out var label);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                UIFactory.Size(btn, -1, 1, 62);
                rowButtons.Add(btn);
                rowLabels.Add(label);
            }

            // Paging
            var pager = UIFactory.Row(bg.transform, "Pager", 64);
            prevPage = UIFactory.Button(pager, "< Prev page", 30, () => SetPage(page - 1));
            UIFactory.Size(prevPage, 260);
            pageText = UIFactory.Label(pager, "", 28, TextAlignmentOptions.Center, UIFactory.DimText);
            UIFactory.Size(pageText, -1, 1);
            nextPage = UIFactory.Button(pager, "Next page >", 30, () => SetPage(page + 1));
            UIFactory.Size(nextPage, 260);

            Rebuild();
        }

        public void SetStatus(string message, bool ok)
        {
            if (statusText == null) return;
            statusText.text = message;
            statusText.color = ok ? UIFactory.Good : UIFactory.Bad;
        }

        public void SetLibrary(LibraryResponse lib)
        {
            videos = lib?.videos ?? Array.Empty<MediaItem>();
            tracks = lib?.tracks ?? Array.Empty<MediaItem>();
            // Keep the user's place if the folder still exists.
            foreach (var t in new[] { Tab.Movies, Tab.Music })
            {
                var items = t == Tab.Movies ? videos : tracks;
                string p = path[t];
                bool exists = p == "" || Array.Exists(items, it => it.dir == p || it.dir.StartsWith(p + "/"));
                if (!exists) path[t] = "";
            }
            Rebuild();
        }

        public void SetTab(Tab t)
        {
            tab = t;
            page = 0;
            Rebuild();
        }

        void GoUp()
        {
            string p = path[tab];
            int slash = p.LastIndexOf('/');
            path[tab] = slash < 0 ? "" : p.Substring(0, slash);
            page = 0;
            Rebuild();
        }

        void Enter(string folder)
        {
            path[tab] = folder;
            page = 0;
            Rebuild();
        }

        int RootCount()
        {
            var roots = new HashSet<string>();
            foreach (var it in tab == Tab.Movies ? videos : tracks)
            {
                int slash = it.dir.IndexOf('/');
                roots.Add(slash < 0 ? it.dir : it.dir.Substring(0, slash));
            }
            return roots.Count;
        }

        void Rebuild()
        {
            if (rowButtons.Count == 0) return;
            var items = tab == Tab.Movies ? videos : tracks;
            string p = path[tab];

            // Single root folder: start inside it.
            if (p == "" && RootCount() == 1 && items.Length > 0)
            {
                int slash = items[0].dir.IndexOf('/');
                p = slash < 0 ? items[0].dir : items[0].dir.Substring(0, slash);
            }

            entries.Clear();
            var seenFolders = new HashSet<string>();
            var filesHere = new List<MediaItem>();
            foreach (var it in items)
            {
                string rel;
                if (p == "") rel = it.dir;
                else if (it.dir == p) { filesHere.Add(it); continue; }
                else if (it.dir.StartsWith(p + "/")) rel = it.dir.Substring(p.Length + 1);
                else continue;

                int slash = rel.IndexOf('/');
                string child = slash < 0 ? rel : rel.Substring(0, slash);
                if (seenFolders.Add(child))
                {
                    string full = p == "" ? child : p + "/" + child;
                    entries.Add(new Entry { label = $"<b>{Escape(child)}</b>  <color=#7f8a9e>›</color>", folderPath = full });
                }
            }

            if (tab == Tab.Music && filesHere.Count > 0)
            {
                var folderTracks = filesHere;
                entries.Insert(0, new Entry { label = $"<color=#8fb0ff>Play all ({folderTracks.Count})</color>", action = () => TracksChosen?.Invoke(folderTracks, 0, false) });
                if (folderTracks.Count > 1)
                    entries.Insert(1, new Entry { label = "<color=#8fb0ff>Shuffle all</color>", action = () => TracksChosen?.Invoke(folderTracks, UnityEngine.Random.Range(0, folderTracks.Count), true) });
            }
            foreach (var it in filesHere)
            {
                entries.Add(new Entry { label = $"{Escape(it.title)}  <color=#7f8a9e><size=70%>{it.ext.ToUpperInvariant()}</size></color>", item = it });
            }

            // Tabs / breadcrumb
            SetTabLook(moviesTab, tab == Tab.Movies);
            SetTabLook(musicTab, tab == Tab.Music);
            bool atTop = path[tab] == "" || (RootCount() == 1 && !path[tab].Contains("/"));
            backButton.interactable = !atTop;
            pathText.text = p == "" ? (tab == Tab.Movies ? "All videos" : "All music") : Escape(p.Replace("/", "  /  "));

            if (items.Length == 0)
            {
                entries.Add(new Entry
                {
                    label = tab == Tab.Movies
                        ? "<color=#9aa3b5>No videos found. Set \"videoDirs\" in server/config.json, then Refresh.</color>"
                        : "<color=#9aa3b5>No music found. Set \"musicDirs\" in server/config.json, then Refresh.</color>",
                });
            }

            int pages = Mathf.Max(1, Mathf.CeilToInt(entries.Count / (float)RowsPerPage));
            page = Mathf.Clamp(page, 0, pages - 1);
            ShowPage(pages);
        }

        void SetPage(int p)
        {
            page = p;
            int pages = Mathf.Max(1, Mathf.CeilToInt(entries.Count / (float)RowsPerPage));
            page = Mathf.Clamp(page, 0, pages - 1);
            ShowPage(pages);
        }

        void ShowPage(int pages)
        {
            for (int i = 0; i < RowsPerPage; i++)
            {
                int idx = page * RowsPerPage + i;
                var btn = rowButtons[i];
                btn.onClick.RemoveAllListeners();
                if (idx >= entries.Count)
                {
                    btn.gameObject.SetActive(false);
                    continue;
                }
                btn.gameObject.SetActive(true);
                var e = entries[idx];
                rowLabels[i].text = e.label;
                btn.interactable = e.folderPath != null || e.item != null || e.action != null;
                if (e.folderPath != null)
                {
                    string f = e.folderPath;
                    btn.onClick.AddListener(() => Enter(f));
                }
                else if (e.action != null)
                {
                    var a = e.action;
                    btn.onClick.AddListener(() => a());
                }
                else if (e.item != null)
                {
                    var item = e.item;
                    btn.onClick.AddListener(() => OnItem(item));
                }
            }
            pageText.text = pages > 1 ? $"Page {page + 1} / {pages}" : "";
            prevPage.interactable = page > 0;
            nextPage.interactable = page < pages - 1;
        }

        void OnItem(MediaItem item)
        {
            if (tab == Tab.Movies)
            {
                VideoChosen?.Invoke(item);
                return;
            }
            // Play the folder from this track on.
            var folder = new List<MediaItem>();
            foreach (var t in tracks) if (t.dir == item.dir) folder.Add(t);
            TracksChosen?.Invoke(folder, Mathf.Max(0, folder.IndexOf(item)), false);
        }

        static void SetTabLook(Button b, bool selected)
        {
            var c = b.colors;
            c.normalColor = selected ? UIFactory.Accent : UIFactory.ButtonBg;
            c.selectedColor = c.normalColor;
            b.colors = c;
        }

        /// <summary>Stops file names like "<Untitled>" being read as rich-text tags.</summary>
        static string Escape(string s) => s == null ? "" : s.Replace("<", "‹").Replace(">", "›");
    }
}
