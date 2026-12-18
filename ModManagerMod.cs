using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using MelonLoader.Utils;
using System.IO;
using System.Text;
using Il2Cpp;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(PhasmoModManager.ModManagerMod), "Mod Manager", "1.0.0", "You")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace PhasmoModManager
{
    /// <summary>
    /// Мод-менеджер в стиле журнала Phasmophobia.
    ///
    /// СТАНДАРТ НАСТРОЕК (ничего подключать не нужно, только MelonPreferences):
    ///   Другой мод создаёт категорию MelonPreferences с Identifier == имени мода
    ///   (MelonInfo.Name, пробелы/регистр не важны) и в Description записи добавляет тег "#mm":
    ///
    ///     var cat = MelonPreferences.CreateCategory("My Mod");
    ///     cat.CreateEntry("Enabled", true, "Включить мод", description: "Включить мод #mm");
    ///     cat.CreateEntry("Speed", 1.5f, "Скорость", description: "#mm");
    ///
    ///   Поддерживаются: bool (On/Off), int/float (− / +), enum (переключение по кругу).
    ///   Текст до/после "#mm" используется как подпись строки (если пусто - DisplayName).
    ///   Хоткей: F10 (открыть/закрыть), Esc закрывает.
    /// </summary>
    public class ModManagerMod : MelonMod
    {
        private const string Tag = "#mm";
        private const KeyCode ToggleKey = KeyCode.F10;

        private MelonPreferences_Category _own;
        private MelonPreferences_Entry<bool> _showAll;
        private MelonPreferences_Entry<bool> _showButton;
        private MelonPreferences_Entry<string> _anchorText;
        private float _nextScan;
        private bool _injectedEver;
        private bool _esWasEnabled;
        private const string ButtonName = "ModManagerButton";

        private bool _open;
        private bool _prevCursorVisible;
        private CursorLockMode _prevLock;

        private int _selected;
        private Vector2 _listScroll, _setScroll;

        private Texture2D _paper, _paperDark, _tapeDark, _tapeLight, _line, _dim;
        private GUIStyle _title, _label, _small, _tapeOn, _tapeOff, _rowSel, _tab;
        private bool _stylesReady;
        private Font _font;

        public override void OnInitializeMelon()
        {
            _own = MelonPreferences.CreateCategory("ModManager", "Mod Manager");
            _showAll = _own.CreateEntry("ShowAllPreferences", false,
                "Показывать все настройки модов (не только с тегом #mm)");
            _showButton = _own.CreateEntry("ShowMenuButton", true,
                "Показывать кнопку Mods, когда виден курсор (меню)");
            _anchorText = _own.CreateEntry("PauseMenuAnchorButtonText", "Resume",
                "Текст кнопки Pause Menu, которая клонируется для кнопки Mods (если не находится - смените)");
            LoggerInstance.Msg($"F9 - дамп UI в UserData\\ModManager_UIDump.txt. Mod Manager загружен.");
            LoggerInstance.Msg($"Mod Manager загружен. Нажмите {ToggleKey} для открытия.");
        }

        public override void OnUpdate()
        {
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f;
                try { TryInjectPauseButton(); }
                catch (Exception ex) { LoggerInstance.Warning("Inject: " + ex.Message); }
            }

            // Игра может повторно захватывать курсор - удерживаем свободным, пока открыто.
            if (_open)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void SetOpen(bool value)
        {
            if (value == _open) return;
            _open = value;
            if (_open)
            {
                _prevCursorVisible = Cursor.visible;
                _prevLock = Cursor.lockState;
                // Отключаем EventSystem, чтобы клики не проваливались в меню под окном (IMGUI от него не зависит)
                if (EventSystem.current != null) { _esWasEnabled = EventSystem.current.enabled; EventSystem.current.enabled = false; }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            else
            {
                Cursor.visible = _prevCursorVisible;
                Cursor.lockState = _prevLock;
                if (EventSystem.current != null && _esWasEnabled) EventSystem.current.enabled = true;
                MelonPreferences.Save();
            }
        }

        // ------------------------------------------------------------ кнопка в Pause Menu

        private static string TextOf(GameObject go)
        {
            var tmp = go.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null) return tmp.text;
            var t = go.GetComponentInChildren<Text>(true);
            return t != null ? t.text : null;
        }

        private static void SetText(GameObject go, string s)
        {
            foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true)) tmp.text = s;
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = s;
        }

        /// <summary>
        /// Берём реальный Il2Cpp.PauseMenuController (из Assembly-CSharp): его поле mainMenu - страница
        /// Pause Menu с кнопками. Берём там кнопку-шаблон (та, что вызывает метод "Options", иначе первую),
        /// клонируем её рядом (тот же родитель, стиль, шрифт, спрайты) и подменяем текст и onClick.
        /// </summary>
        private Button FindTemplate(GameObject mainMenu)
        {
            Button first = null;
            foreach (var bt in mainMenu.GetComponentsInChildren<Button>(true))
            {
                if (bt == null || bt.name == ButtonName) continue;
                if (first == null) first = bt;
                var ev = bt.onClick;
                for (int i = 0; i < ev.GetPersistentEventCount(); i++)
                {
                    string mn = ev.GetPersistentMethodName(i);
                    if (mn == "Options" || mn == "Resume") return bt;
                }
            }
            return first;
        }

        private void TryInjectPauseButton()
        {
            var pmc = UnityEngine.Object.FindObjectOfType<PauseMenuController>();
            if (pmc == null || pmc.mainMenu == null) return;
            var b = FindTemplate(pmc.mainMenu);
            if (b == null) return;

            {
                var parent = b.transform.parent;
                if (parent == null || parent.Find(ButtonName) != null) return; // уже есть

                var clone = UnityEngine.Object.Instantiate(b.gameObject, parent);
                clone.name = ButtonName;
                clone.SetActive(true);
                SetText(clone, "Mods");
                // Отключаем компоненты локализации, иначе они вернут старый текст кнопки
                foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null && mb.GetType().Name.Contains("Locali")) mb.enabled = false;

                var btn = clone.GetComponent<Button>();
                btn.onClick = new Button.ButtonClickedEvent(); // сбрасывает и постоянные (editor) слушатели
                btn.onClick.AddListener((UnityAction)(() => SetOpen(true)));
                btn.interactable = true;

                // Позиция: если родитель не LayoutGroup - ставим под самой нижней кнопкой
                if (parent.GetComponent<LayoutGroup>() == null)
                {
                    var rt = clone.GetComponent<RectTransform>();
                    float lowest = float.MaxValue;
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var c = parent.GetChild(i) as RectTransform;
                        if (c == null || c.gameObject == clone || !c.gameObject.activeSelf) continue;
                        if (c.GetComponentInChildren<Button>(true) == null) continue;
                        lowest = Math.Min(lowest, c.anchoredPosition.y);
                    }
                    if (lowest < float.MaxValue)
                        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, lowest - rt.rect.height * 1.15f);
                }
                var prt = parent as RectTransform;
                if (prt != null) LayoutRebuilder.ForceRebuildLayoutImmediate(prt);

                _injectedEver = true;
                LoggerInstance.Msg($"Кнопка Mods добавлена в '{parent.name}' (клон '{b.name}').");
                return;
            }
        }

        /// <summary>F9: пишет иерархию всех активных Canvas (имена, компоненты, тексты) в файл.</summary>
        private void DumpUi()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
                    if (cv.gameObject.activeInHierarchy && cv.isRootCanvas) Walk(cv.transform, 0, sb);
                string path = Path.Combine(MelonEnvironment.UserDataDirectory, "ModManager_UIDump.txt");
                File.WriteAllText(path, sb.ToString());
                LoggerInstance.Msg("UI dump: " + path);
            }
            catch (Exception ex) { LoggerInstance.Error("Dump: " + ex); }
        }

        private static void Walk(Transform t, int depth, StringBuilder sb)
        {
            if (!t.gameObject.activeSelf) return;
            sb.Append(' ', depth * 2).Append(t.name).Append("  [");
            foreach (var c in t.GetComponents<Component>())
                if (c != null) sb.Append(c.GetType().Name).Append(' ');
            sb.Append(']');
            var tmp = t.GetComponent<TMP_Text>();
            if (tmp != null) sb.Append("  \"").Append(tmp.text).Append('"');
            sb.AppendLine();
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1, sb);
        }

        // ------------------------------------------------------------ данные

        private class ModInfo
        {
            public string Name, Author, Version, Desc;
            public bool IsPlugin;
        }

        private static string Norm(string s) =>
            new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        private List<ModInfo> GetMods()
        {
            var list = new List<ModInfo>();
            foreach (var m in MelonMod.RegisteredMelons)
                list.Add(new ModInfo { Name = m.Info.Name, Author = m.Info.Author, Version = m.Info.Version });
            foreach (var p in MelonPlugin.RegisteredMelons)
                list.Add(new ModInfo { Name = p.Info.Name, Author = p.Info.Author, Version = p.Info.Version, IsPlugin = true });
            return list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private List<MelonPreferences_Entry> GetSettings(ModInfo mod)
        {
            var res = new List<MelonPreferences_Entry>();
            string key = Norm(mod.Name);
            foreach (var cat in MelonPreferences.Categories)
            {
                if (Norm(cat.Identifier) != key && Norm(cat.DisplayName) != key) continue;
                foreach (var e in cat.Entries)
                {
                    if (e.IsHidden) continue;
                    bool tagged = (e.Description ?? "").Contains(Tag);
                    if (!tagged && !_showAll.Value) continue;
                    var t = e.BoxedValue?.GetType();
                    if (t == null) continue;
                    if (t == typeof(bool) || t == typeof(int) || t == typeof(float) || t.IsEnum)
                        res.Add(e);
                }
            }
            return res;
        }

        private static string Caption(MelonPreferences_Entry e)
        {
            string d = (e.Description ?? "").Replace(Tag, "").Trim();
            if (d.Length > 0) return d;
            return string.IsNullOrEmpty(e.DisplayName) ? e.Identifier : e.DisplayName;
        }

        // ------------------------------------------------------------ стили

        private static Texture2D Tex(Color c)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.SetPixels(new[] { c, c, c, c });
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private void InitStyles()
        {
            if (_stylesReady && _paper != null) return;

            _paper = Tex(new Color(0.93f, 0.89f, 0.79f));
            _paperDark = Tex(new Color(0.80f, 0.75f, 0.64f));
            _tapeDark = Tex(new Color(0.27f, 0.27f, 0.27f));
            _tapeLight = Tex(new Color(0.88f, 0.84f, 0.74f));
            _line = Tex(new Color(0.55f, 0.52f, 0.45f, 0.6f));
            _dim = Tex(new Color(0f, 0f, 0f, 0.55f));

            // Рукописный шрифт Windows (Ink Free - Win10+), запасной - Segoe Script.
            try { _font = Font.CreateDynamicFontFromOSFont(new[] { "Ink Free", "Segoe Script", "Segoe Print", "Arial" }, 24); }
            catch { _font = null; }

            GUIStyle Make(int size, Color col, TextAnchor a, Texture2D bg = null)
            {
                var s = new GUIStyle();
                s.font = _font;
                s.fontSize = size;
                s.alignment = a;
                s.normal.textColor = col;
                s.hover.textColor = col;
                s.active.textColor = col;
                if (bg != null) { s.normal.background = bg; s.hover.background = bg; s.active.background = bg; }
                s.clipping = TextClipping.Clip;
                return s;
            }

            var ink = new Color(0.08f, 0.08f, 0.08f);
            _title = Make(30, ink, TextAnchor.MiddleLeft);
            _label = Make(24, ink, TextAnchor.MiddleLeft);
            _small = Make(18, new Color(0.3f, 0.28f, 0.24f), TextAnchor.MiddleLeft);
            _tapeOn = Make(20, Color.white, TextAnchor.MiddleCenter, _tapeDark);
            _tapeOff = Make(20, new Color(0.95f, 0.93f, 0.88f), TextAnchor.MiddleCenter, _tapeLight);
            _rowSel = Make(24, ink, TextAnchor.MiddleLeft, _paperDark);
            _tab = Make(20, ink, TextAnchor.MiddleCenter, _tapeLight);
            _stylesReady = true;
        }

        // ------------------------------------------------------------ отрисовка

        public override void OnGUI()
        {
            var ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown)
            {
                if (ev.keyCode == ToggleKey) { SetOpen(!_open); ev.Use(); }
                else if (_open && ev.keyCode == KeyCode.Escape) { SetOpen(false); ev.Use(); }
            }

            if (ev != null && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.F9) DumpUi();

            InitStyles();

            // Масштаб под разрешение (база 1920x1080)
            float k = Screen.height / 1080f;
            var oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float sw = Screen.width / k, sh = Screen.height / k;

            if (!_open)
            {
                // Кнопка "Mods" вместо пункта меню: показываем, когда курсор виден (меню/пауза).
                if (_showButton.Value && Cursor.visible && !_injectedEver)
                {
                    if (GUI.Button(new Rect(sw - 180, 12, 160, 44), "Mods", _tapeOn))
                        SetOpen(true);
                }
                GUI.matrix = oldMatrix;
                return;
            }

            GUI.DrawTexture(new Rect(0, 0, sw, sh), _dim);

            float bw = 1300, bh = 760;
            var book = new Rect((sw - bw) / 2, (sh - bh) / 2, bw, bh);
            GUI.DrawTexture(book, _paper);
            GUI.DrawTexture(new Rect(book.center.x - 2, book.y, 4, bh), _paperDark); // корешок

            var left = new Rect(book.x + 50, book.y + 40, bw / 2 - 90, bh - 80);
            var right = new Rect(book.center.x + 40, book.y + 40, bw / 2 - 90, bh - 80);

            var mods = GetMods();
            if (_selected >= mods.Count) _selected = 0;

            DrawLeft(left, mods);
            DrawRight(right, mods.Count > 0 ? mods[_selected] : null);

            if (GUI.Button(new Rect(book.xMax - 150, book.y + 6, 130, 34), "Close", _tab))
                SetOpen(false);

            // Поглощаем клики по окну, чтобы они не уходили в игру.
            if (ev != null && (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp) && book.Contains(ev.mousePosition))
                ev.Use();

            GUI.matrix = oldMatrix;
        }

        private void DrawLeft(Rect r, List<ModInfo> mods)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, 44), $"Mod Manager  ({mods.Count})", _title);
            GUI.DrawTexture(new Rect(r.x, r.y + 48, r.width, 2), _line);

            var view = new Rect(r.x, r.y + 56, r.width, r.height - 56);
            const float rowH = 50;
            var content = new Rect(0, 0, view.width - 20, Math.Max(view.height, mods.Count * rowH));
            _listScroll = GUI.BeginScrollView(view, _listScroll, content);
            for (int i = 0; i < mods.Count; i++)
            {
                var row = new Rect(0, i * rowH, content.width, rowH - 4);
                bool sel = i == _selected;
                if (GUI.Button(row, "  " + mods[i].Name, sel ? _rowSel : _label))
                    _selected = i;
                // Состояние: мод на лету выключить нельзя -> "Always On" как в журнале
                GUI.Box(new Rect(row.xMax - 130, row.y + 8, 120, 30), "Always On", _tapeOn);
                GUI.DrawTexture(new Rect(0, row.yMax + 1, content.width, 1), _line);
            }
            GUI.EndScrollView();
        }

        private void DrawRight(Rect r, ModInfo mod)
        {
            if (mod == null)
            {
                GUI.Label(r, "No mods loaded", _title);
                return;
            }

            GUI.Label(new Rect(r.x, r.y, r.width, 44), mod.Name, _title);
            GUI.Label(new Rect(r.x, r.y + 40, r.width, 26),
                $"by {mod.Author}   v{mod.Version}{(mod.IsPlugin ? "   [plugin]" : "")}", _small);
            GUI.DrawTexture(new Rect(r.x, r.y + 72, r.width, 2), _line);

            var settings = GetSettings(mod);
            var view = new Rect(r.x, r.y + 80, r.width, r.height - 80);

            if (settings.Count == 0)
            {
                GUI.Label(view, "У этого мода нет настроек Mod Manager.\n(тег #mm в Description записи MelonPreferences)", _small);
                return;
            }

            const float rowH = 56;
            var content = new Rect(0, 0, view.width - 20, Math.Max(view.height, settings.Count * rowH));
            _setScroll = GUI.BeginScrollView(view, _setScroll, content);
            for (int i = 0; i < settings.Count; i++)
            {
                var e = settings[i];
                float y = i * rowH;
                GUI.Label(new Rect(0, y, content.width - 270, rowH - 6), Caption(e), _label);
                DrawControl(new Rect(content.width - 260, y + 8, 260, 34), e);
                GUI.DrawTexture(new Rect(0, y + rowH - 3, content.width, 1), _line);
            }
            GUI.EndScrollView();
        }

        private void DrawControl(Rect r, MelonPreferences_Entry e)
        {
            object v = e.BoxedValue;
            object nv = v;

            if (v is bool b)
            {
                float w = (r.width - 10) / 2;
                if (GUI.Button(new Rect(r.x, r.y, w, r.height), "On", b ? _tapeOn : _tapeOff)) nv = true;
                if (GUI.Button(new Rect(r.x + w + 10, r.y, w, r.height), "Off", b ? _tapeOff : _tapeOn)) nv = false;
            }
            else if (v is int i)
            {
                if (GUI.Button(new Rect(r.x, r.y, 50, r.height), "-", _tapeOn)) nv = i - 1;
                GUI.Label(new Rect(r.x + 50, r.y, r.width - 100, r.height), i.ToString(), CenterLabel());
                if (GUI.Button(new Rect(r.xMax - 50, r.y, 50, r.height), "+", _tapeOn)) nv = i + 1;
            }
            else if (v is float f)
            {
                if (GUI.Button(new Rect(r.x, r.y, 50, r.height), "-", _tapeOn)) nv = (float)Math.Round(f - 0.1f, 2);
                GUI.Label(new Rect(r.x + 50, r.y, r.width - 100, r.height), f.ToString("0.0#"), CenterLabel());
                if (GUI.Button(new Rect(r.xMax - 50, r.y, 50, r.height), "+", _tapeOn)) nv = (float)Math.Round(f + 0.1f, 2);
            }
            else if (v != null && v.GetType().IsEnum)
            {
                if (GUI.Button(r, v.ToString(), _tapeOn))
                {
                    var vals = Enum.GetValues(v.GetType());
                    int idx = Array.IndexOf(vals, v);
                    nv = vals.GetValue((idx + 1) % vals.Length);
                }
            }

            if (!Equals(nv, v))
            {
                try
                {
                    e.BoxedValue = nv;
                    MelonPreferences.Save();
                }
                catch (Exception ex) { LoggerInstance.Warning($"Не удалось применить {e.Identifier}: {ex.Message}"); }
            }
        }

        private GUIStyle _center;
        private GUIStyle CenterLabel()
        {
            if (_center == null)
            {
                _center = new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter };
            }
            return _center;
        }
    }
}
