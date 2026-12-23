using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace NexLink.Core
{
    public class DeckButtonItem
    {
        public string Id { get; set; }
        public string Profile { get; set; }
        public string Label { get; set; }
        public string Icon { get; set; }
        public string Accent { get; set; }
        public string ActionType { get; set; } // macro | combo | text | url | app
        public string ActionValue { get; set; }

        internal DeckButtonItem Copy() { return (DeckButtonItem)MemberwiseClone(); }
    }

    public class DeckProfileManager
    {
        private readonly string _filePath;
        private readonly object _lock = new object();
        private List<DeckButtonItem> _buttons;
        private bool _preserveOriginal;

        public DeckProfileManager(string dataDir)
        {
            Directory.CreateDirectory(dataDir);
            _filePath = Path.Combine(dataDir, "deck_profiles.json");
            _buttons = LoadOrSeed();
        }

        public List<DeckButtonItem> GetAll()
        {
            lock (_lock)
            {
                return _buttons.ConvertAll(button => button.Copy());
            }
        }

        public DeckButtonItem AddOrUpdate(DeckButtonItem item)
        {
            if (item == null) return null;
            lock (_lock)
            {
                if (string.IsNullOrEmpty(item.Id))
                {
                    item.Id = "btn_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                }
                if (string.IsNullOrEmpty(item.Profile)) item.Profile = "Default";
                if (string.IsNullOrEmpty(item.Icon)) item.Icon = "⚡";
                if (string.IsNullOrEmpty(item.Accent)) item.Accent = "cyan";

                int idx = -1;
                for (int i = 0; i < _buttons.Count; i++)
                {
                    if (_buttons[i].Id == item.Id) { idx = i; break; }
                }
                var next = new List<DeckButtonItem>(_buttons);
                if (idx >= 0) next[idx] = item.Copy();
                else next.Add(item.Copy());
                SaveUnsafe(next);
                return item;
            }
        }

        public bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (_lock)
            {
                for (int i = 0; i < _buttons.Count; i++)
                {
                    if (_buttons[i].Id == id)
                    {
                        var next = new List<DeckButtonItem>(_buttons);
                        next.RemoveAt(i);
                        SaveUnsafe(next);
                        return true;
                    }
                }
                return false;
            }
        }

        public bool ResetDefaults()
        {
            lock (_lock)
            {
                SaveUnsafe(CreateDefaultButtons());
                return true;
            }
        }

        public DeckButtonItem FindById(string id)
        {
            lock (_lock)
            {
                for (int i = 0; i < _buttons.Count; i++)
                {
                    if (_buttons[i].Id == id) return _buttons[i].Copy();
                }
                return null;
            }
        }

        public static void ExecuteAction(DeckButtonItem btn, Action<string> runMacro)
        {
            if (btn == null) return;
            string t = (btn.ActionType ?? "macro").ToLowerInvariant();
            string v = btn.ActionValue ?? "";
            if (t == "macro" && runMacro != null)
            {
                runMacro(v);
            }
            else if (t == "combo")
            {
                InputInjector.SendKeyCombo(v);
            }
            else if (t == "text")
            {
                InputInjector.TypeUnicodeText(v);
            }
            else if (t == "url")
            {
                if (v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || v.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    try { Process.Start(v); } catch { }
                }
            }
            else if (t == "app")
            {
                try { Process.Start(v); } catch { }
            }
        }

        private List<DeckButtonItem> LoadOrSeed()
        {
            if (File.Exists(_filePath))
            {
                try
                {
                    string json = File.ReadAllText(_filePath, Encoding.UTF8);
                    System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                    List<DeckButtonItem> loaded = ser.Deserialize<List<DeckButtonItem>>(json);
                    if (loaded != null && loaded.TrueForAll(item => item != null && !string.IsNullOrEmpty(item.Id))) return loaded;
                }
                catch { }
                _preserveOriginal = true;
                return CreateDefaultButtons();
            }
            List<DeckButtonItem> defaults = CreateDefaultButtons();
            try { JsonFile.Save(_filePath, defaults); } catch (IOException) { }
            return defaults;
        }

        private void SaveUnsafe(List<DeckButtonItem> next)
        {
            string backup = _preserveOriginal ? _filePath + "." + Guid.NewGuid().ToString("N") + ".bak" : null;
            JsonFile.Save(_filePath, next, backup);
            _preserveOriginal = false;
            _buttons = next;
        }

        public static List<DeckButtonItem> CreateDefaultButtons()
        {
            return new List<DeckButtonItem>
            {
                Btn("def_play", "Default", "Play / Pause", "⏯", "cyan", "macro", "play_pause"),
                Btn("def_prev", "Default", "Bài trước", "⏮", "", "macro", "prev"),
                Btn("def_next", "Default", "Bài sau", "⏭", "", "macro", "next"),
                Btn("def_volu", "Default", "Tăng âm", "🔊", "", "macro", "vol_up"),
                Btn("def_vold", "Default", "Giảm âm", "🔉", "", "macro", "vol_down"),
                Btn("def_mute", "Default", "Tắt tiếng", "🔇", "", "macro", "vol_mute"),
                Btn("def_shot", "Default", "Chụp PC", "📸", "violet", "macro", "screenshot"),
                Btn("def_rply", "Default", "Lưu 30s", "🎬", "cyan", "macro", "save_replay"),
                Btn("def_desk", "Default", "Desktop", "🖥️", "", "macro", "show_desktop"),
                Btn("def_task", "Default", "Task View", "🪟", "", "macro", "task_view"),
                Btn("def_atab", "Default", "Alt + Tab", "⇄", "", "macro", "alt_tab"),
                Btn("def_copy", "Default", "Copy", "📄", "", "combo", "CTRL+C"),
                Btn("def_past", "Default", "Paste", "📋", "", "combo", "CTRL+V"),
                Btn("def_undo", "Default", "Hoàn tác", "↩", "", "combo", "CTRL+Z"),
                Btn("def_lock", "Default", "Khóa PC", "🔒", "danger", "macro", "lock"),

                Btn("br_newtab", "Browser", "Tab mới", "➕", "cyan", "combo", "CTRL+T"),
                Btn("br_close", "Browser", "Đóng Tab", "✖", "danger", "combo", "CTRL+W"),
                Btn("br_reopen", "Browser", "Mở lại Tab", "↩", "violet", "combo", "CTRL+SHIFT+T"),
                Btn("br_nexttab", "Browser", "Tab kế", "⇥", "", "combo", "CTRL+TAB"),
                Btn("br_prevtab", "Browser", "Tab trước", "⇤", "", "combo", "CTRL+SHIFT+TAB"),
                Btn("br_reload", "Browser", "Tải lại", "🔄", "", "combo", "F5"),
                Btn("br_back", "Browser", "Quay lại", "⬅", "", "combo", "ALT+LEFT"),
                Btn("br_full", "Browser", "Toàn MH", "⛶", "", "combo", "F11"),
                Btn("br_yt_play", "Browser", "Phát/Dừng", "⏯", "cyan", "macro", "play_pause"),

                Btn("dev_pal", "Dev", "Command Pal", "⌘", "cyan", "combo", "CTRL+SHIFT+P"),
                Btn("dev_save", "Dev", "Lưu file", "💾", "", "combo", "CTRL+S"),
                Btn("dev_run", "Dev", "Run / F5", "▶", "cyan", "combo", "F5"),
                Btn("dev_term", "Dev", "Terminal", "💻", "violet", "combo", "CTRL+J"),
                Btn("dev_find", "Dev", "Tìm kiếm", "🔍", "", "combo", "CTRL+SHIFT+F"),
                Btn("dev_fmt", "Dev", "Format Code", "✨", "", "combo", "SHIFT+ALT+F"),
                Btn("dev_cmt", "Dev", "Comment", "💬", "", "combo", "CTRL+K"),
                Btn("dev_undo", "Dev", "Undo", "↩", "", "combo", "CTRL+Z"),

                Btn("med_play", "Media", "Play / Pause", "⏯", "cyan", "macro", "play_pause"),
                Btn("med_prev", "Media", "Bài trước", "⏮", "", "macro", "prev"),
                Btn("med_next", "Media", "Bài sau", "⏭", "", "macro", "next"),
                Btn("med_back", "Media", "Tua lùi", "⏪", "", "combo", "LEFT"),
                Btn("med_fwd", "Media", "Tua tới", "⏩", "", "combo", "RIGHT"),
                Btn("med_volu", "Media", "Tăng âm", "🔊", "", "macro", "vol_up"),
                Btn("med_vold", "Media", "Giảm âm", "🔉", "", "macro", "vol_down"),
                Btn("med_mute", "Media", "Tắt tiếng", "🔇", "danger", "macro", "vol_mute"),
                Btn("med_full", "Media", "Fullscreen", "⛶", "violet", "combo", "F"),

                Btn("off_save", "Office", "Lưu (Ctrl+S)", "💾", "cyan", "combo", "CTRL+S"),
                Btn("off_undo", "Office", "Undo", "↩", "", "combo", "CTRL+Z"),
                Btn("off_redo", "Office", "Redo", "↪", "", "combo", "CTRL+Y"),
                Btn("off_bold", "Office", "In đậm", "𝐁", "", "combo", "CTRL+B"),
                Btn("off_copy", "Office", "Copy", "📄", "", "combo", "CTRL+C"),
                Btn("off_past", "Office", "Paste", "📋", "", "combo", "CTRL+V"),
                Btn("off_shot", "Office", "Chụp PC", "📸", "violet", "macro", "screenshot")
            };
        }

        private static DeckButtonItem Btn(string id, string profile, string label, string icon, string accent, string type, string val)
        {
            return new DeckButtonItem
            {
                Id = id,
                Profile = profile,
                Label = label,
                Icon = icon,
                Accent = accent,
                ActionType = type,
                ActionValue = val
            };
        }
    }
}
