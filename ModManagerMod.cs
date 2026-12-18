using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Il2Cpp;
using Il2CppTMPro;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(PhasmoModManager.ModManagerMod), "Mod Manager", "1.0.0", "PadhiyDyx")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace PhasmoModManager
{
    /// <summary>
    /// Мод-менеджер в стиле журнала Phasmophobia, встроенный прямо в 3D-журнал Pause Menu.
    ///
    /// СТАНДАРТ НАСТРОЕК (ничего подключать не нужно, только MelonPreferences):
    ///   Другой мод создаёт категорию MelonPreferences с Identifier == имени мода
    ///   (MelonInfo.Name, пробелы/регистр не важны) и в Description записи добавляет тег "#mm":
    ///
    ///     var cat = MelonPreferences.CreateCategory("My Mod");
    ///     cat.CreateEntry("Enabled", true, "Включить мод", description: "Включить мод #mm");
    ///     cat.CreateEntry("Speed", 1.5f, "Скорость", description: "#mm");
    ///
    ///   Поддерживаются: bool (On/Off), int/float (- / +), enum (переключение по кругу).
    ///   Текст до/после "#mm" используется как подпись строки (если пусто - DisplayName).
    ///   Хоткей: F10 (открыть/закрыть), F9 (дамп UI).
    /// </summary>
    public class ModManagerMod : MelonMod
    {
        private const string Tag = "#mm";
        private const KeyCode ToggleKey = KeyCode.F10;
        private const string ButtonName = "ModManagerButton";
        private const string PageName = "ModManagerPage";
        private const string RightPageName = "ModManagerRightPage";
        private const int MaxRowsPerPage = 4;

        private MelonPreferences_Category _own;
        private MelonPreferences_Entry<bool> _showAll;

        private float _nextScan;
        private bool _pageOpen;
        private bool _pausedByUs;
        private int _selectedMod;
        private int _modPage;
        private int _setPage;
        private bool _shiftHeld;

        // Ссылки на родные объекты Pause Menu
        private PauseMenuController _pmc;
        private GameObject _pauseHome;
        private GameObject _pauseRoot;
        private GameObject _btnTemplate;
        private GameObject _leftPage;
        private GameObject _rightPage;
        private TMP_FontAsset _gameFont;
        private Sprite _darkTapeSprite;
        private Color _darkTapeColor = new Color(0.24f, 0.24f, 0.24f, 0.96f);

        private static readonly Color TapeActiveColor = new Color(0.18f, 0.18f, 0.18f, 0.94f);
        private static readonly Color TapeInactiveColor = new Color(0.84f, 0.79f, 0.68f, 0.82f);
        private static readonly Color TapeTabColor = new Color(0.88f, 0.84f, 0.74f, 0.90f);
        private static readonly Color InkColor = new Color(0.10f, 0.09f, 0.08f, 1f);
        private static readonly Color SubInkColor = new Color(0.32f, 0.29f, 0.25f, 1f);
        private static readonly Color RuleLineColor = new Color(0.45f, 0.41f, 0.34f, 0.45f);

        public override void OnInitializeMelon()
        {
            _own = MelonPreferences.CreateCategory("ModManager", "Mod Manager");
            _showAll = _own.CreateEntry("ShowAllPreferences", false,
                display_name: "Показывать все настройки",
                description: "Показывать все настройки #mm");
            LoggerInstance.Msg("Mod Manager загружен. Кнопка Mods добавится в Pause Menu, хоткей F10.");
        }

        public override void OnUpdate()
        {
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.5f;
                try { TryInjectIntoPauseMenu(); }
                catch (Exception ex) { LoggerInstance.Warning("Inject: " + ex.Message); }
            }

            // Если игрок закрыл журнал через ESC или кнопку вкладки - синхронно закрываем нашу страницу
            if (_pageOpen && (_pauseRoot == null || !_pauseRoot.activeInHierarchy))
            {
                CloseModPage(resumeGame: false);
            }
        }

        public override void OnGUI()
        {
            var ev = Event.current;
            if (ev == null) return;
            _shiftHeld = ev.shift;
            if (ev.type != EventType.KeyDown) return;

            if (ev.keyCode == KeyCode.F9)
            {
                DumpUi();
                ev.Use();
            }
            else if (ev.keyCode == ToggleKey)
            {
                ToggleByHotkey();
                ev.Use();
            }
        }

        private void ToggleByHotkey()
        {
            if (_pageOpen)
            {
                CloseModPage(resumeGame: _pausedByUs);
                return;
            }

            var pmc = UnityEngine.Object.FindObjectOfType<PauseMenuController>();
            if (pmc == null) return;

            bool alreadyPaused = pmc.mainMenu != null && pmc.mainMenu.activeInHierarchy;
            if (!alreadyPaused)
            {
                try { pmc.Pause(); _pausedByUs = true; }
                catch { _pausedByUs = false; }
            }
            else
            {
                _pausedByUs = false;
            }

            TryInjectIntoPauseMenu();
            OpenModPage();
        }

        // ------------------------------------------------------------ внедрение в Pause Menu

        private void TryInjectIntoPauseMenu()
        {
            var pmc = UnityEngine.Object.FindObjectOfType<PauseMenuController>();
            if (pmc == null || pmc.mainMenu == null || !pmc.mainMenu.activeInHierarchy) return;

            _pmc = pmc;
            _pauseHome = pmc.mainMenu;
            _pauseRoot = _pauseHome.transform.parent != null ? _pauseHome.transform.parent.gameObject : null;

            var homeTransform = _pauseHome.transform;
            if (homeTransform.Find(ButtonName) == null)
            {
                var resumeTr = homeTransform.Find("Resume");
                var optionsTr = homeTransform.Find("Options");
                var leaveTr = homeTransform.Find("Leave");
                var tpl = leaveTr ?? optionsTr ?? resumeTr;
                if (tpl == null) return;

                _btnTemplate = tpl.gameObject;
                var titleTmp = _pauseHome.GetComponentInChildren<TMP_Text>(true);
                if (titleTmp != null) _gameFont = titleTmp.font;
                FindVanillaDarkTape();

                var clone = UnityEngine.Object.Instantiate(_btnTemplate, homeTransform);
                clone.name = ButtonName;
                clone.SetActive(true);
                clone.transform.localScale = tpl.localScale;
                clone.transform.localRotation = tpl.localRotation;
                clone.transform.SetAsLastSibling();

                StripNonTextScripts(clone);
                SetButtonText(clone, "Mods");
                RebindButton(clone, () =>
                {
                    _pausedByUs = false;
                    OpenModPage();
                });

                // Ставим кнопку Mods на место Leave, а Leave сдвигаем на один шаг ниже (Mods перед Выйти из игры)
                if (_pauseHome.GetComponent<LayoutGroup>() == null)
                {
                    var rt = clone.GetComponent<RectTransform>();
                    var tplRt = tpl.GetComponent<RectTransform>();
                    rt.sizeDelta = tplRt.sizeDelta;
                    rt.anchorMin = tplRt.anchorMin;
                    rt.anchorMax = tplRt.anchorMax;
                    rt.pivot = tplRt.pivot;

                    float step = 80f;
                    if (optionsTr != null && leaveTr != null)
                        step = Math.Abs(optionsTr.GetComponent<RectTransform>().anchoredPosition.y -
                                        leaveTr.GetComponent<RectTransform>().anchoredPosition.y);
                    else if (resumeTr != null && optionsTr != null)
                        step = Math.Abs(resumeTr.GetComponent<RectTransform>().anchoredPosition.y -
                                        optionsTr.GetComponent<RectTransform>().anchoredPosition.y);
                    if (step < 20f) step = 80f;

                    if (leaveTr != null)
                    {
                        var leaveRt = leaveTr.GetComponent<RectTransform>();
                        rt.anchoredPosition = leaveRt.anchoredPosition;
                        leaveRt.anchoredPosition = new Vector2(leaveRt.anchoredPosition.x, leaveRt.anchoredPosition.y - step);
                        leaveTr.SetAsLastSibling();
                    }
                    else
                    {
                        rt.anchoredPosition = new Vector2(tplRt.anchoredPosition.x, tplRt.anchoredPosition.y - step);
                    }
                    LoggerInstance.Msg($"Кнопка Mods добавлена перед Leave (y={rt.anchoredPosition.y:0.#}, step={step:0.#}).");
                }
                else
                {
                    if (leaveTr != null) clone.transform.SetSiblingIndex(leaveTr.GetSiblingIndex());
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_pauseHome.GetComponent<RectTransform>());
                    LoggerInstance.Msg($"Кнопка Mods добавлена в LayoutGroup '{_pauseHome.name}' перед Leave.");
                }
            }
        }

        // ------------------------------------------------------------ родные страницы в журнале

        private void OpenModPage()
        {
            if (_pauseHome == null || _pauseRoot == null || _btnTemplate == null) return;
            EnsurePagesCreated();
            if (_leftPage == null || _rightPage == null) return;

            _pauseHome.SetActive(false);
            _leftPage.SetActive(true);
            _rightPage.SetActive(true);
            _pageOpen = true;
            RefreshPages();
        }

        private void CloseModPage(bool resumeGame)
        {
            _pageOpen = false;
            if (_leftPage != null) _leftPage.SetActive(false);
            if (_rightPage != null) _rightPage.SetActive(false);
            if (_pauseHome != null && _pauseRoot != null && _pauseRoot.activeInHierarchy)
                _pauseHome.SetActive(true);

            MelonPreferences.Save();

            if (resumeGame && _pmc != null)
            {
                _pausedByUs = false;
                try { _pmc.Resume(); } catch { }
            }
        }

        private void EnsurePagesCreated()
        {
            if (_leftPage != null && _rightPage != null) return;

            var parent = _pauseRoot.transform;
            var existingL = parent.Find(PageName);
            var existingR = parent.Find(RightPageName);
            if (existingL != null && existingR != null)
            {
                _leftPage = existingL.gameObject;
                _rightPage = existingR.gameObject;
                return;
            }

            var homeRt = _pauseHome.GetComponent<RectTransform>();

            _leftPage = new GameObject(PageName);
            _leftPage.transform.SetParent(parent, false);
            var lRt = _leftPage.AddComponent<RectTransform>();
            CopyRect(homeRt, lRt);
            _leftPage.SetActive(false);

            _rightPage = new GameObject(RightPageName);
            _rightPage.transform.SetParent(parent, false);
            var rRt = _rightPage.AddComponent<RectTransform>();
            CopyRect(homeRt, rRt);
            // Если 1 Pause Home смещён влево, зеркалим его на правую страницу книги; иначе сдвигаем вправо
            float mirrorX = Math.Abs(homeRt.anchoredPosition.x) > 30f ? -homeRt.anchoredPosition.x : homeRt.anchoredPosition.x + Math.Max(homeRt.rect.width, 420f);
            rRt.anchoredPosition = new Vector2(mirrorX, homeRt.anchoredPosition.y);
            _rightPage.SetActive(false);
        }

        private static void CopyRect(RectTransform src, RectTransform dst)
        {
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.sizeDelta = src.sizeDelta;
            dst.anchoredPosition = src.anchoredPosition;
            dst.localRotation = src.localRotation;
            dst.localScale = src.localScale;
        }

        private float MeasureBaseFont()
        {
            if (_btnTemplate != null)
            {
                var t = _btnTemplate.GetComponentInChildren<TMP_Text>(true);
                if (t != null)
                {
                    float fs = t.enableAutoSizing ? Math.Max(t.fontSize, t.fontSizeMax * 0.75f) : t.fontSize;
                    if (fs > 10f) return fs;
                }
            }
            return 42f;
        }

        private void RefreshPages()
        {
            ClearChildren(_leftPage.transform);
            ClearChildren(_rightPage.transform);

            var mods = GetMods();
            if (_selectedMod >= mods.Count) _selectedMod = 0;

            var lRect = _leftPage.GetComponent<RectTransform>().rect;
            float pageW = Math.Max(lRect.width, 650f);
            float pageH = Math.Max(lRect.height, 850f);
            float padX = pageW * 0.07f;
            float innerW = pageW - padX * 2f;

            float baseFs = MeasureBaseFont();
            float tplH = _btnTemplate != null ? Math.Max(_btnTemplate.GetComponent<RectTransform>().rect.height, 64f) : 72f;
            float rowStep = Math.Max(tplH * 1.22f, pageH * 0.112f);
            float topY = pageH * 0.40f;
            float subY = topY - baseFs * 1.40f;
            float bottomY = -pageH * 0.41f;

            // --- Левая страница: заголовок и список модов в стиле журнала ---
            CreateText(_leftPage.transform, "Mod Manager", baseFs * 1.20f, InkColor, TextAlignmentOptions.MidlineLeft,
                new Vector2(0f, topY), new Vector2(innerW, baseFs * 1.5f));

            CreateTapeStrip(_leftPage.transform, new Vector2(-innerW * 0.28f, subY), new Vector2(innerW * 0.38f, tplH * 0.60f), TapeTabColor);
            CreateText(_leftPage.transform, $"Mods ({mods.Count})", baseFs * 0.72f, InkColor, TextAlignmentOptions.Center,
                new Vector2(-innerW * 0.28f, subY), new Vector2(innerW * 0.38f, tplH * 0.60f));

            CreateTapeStrip(_leftPage.transform, new Vector2(innerW * 0.28f, subY), new Vector2(innerW * 0.34f, tplH * 0.60f), TapeTabColor);
            CreateText(_leftPage.transform, "Status", baseFs * 0.72f, InkColor, TextAlignmentOptions.Center,
                new Vector2(innerW * 0.28f, subY), new Vector2(innerW * 0.34f, tplH * 0.60f));
            CreateRuleLine(_leftPage.transform, subY - tplH * 0.36f, innerW);

            float listStartY = subY - rowStep * 0.90f;
            float leftSafeBottom = bottomY + rowStep * (mods.Count > MaxRowsPerPage ? 1.55f : 0.75f);
            int modsPerPage = Math.Clamp((int)Math.Floor((listStartY - leftSafeBottom) / rowStep) + 1, 3, MaxRowsPerPage);

            int maxModPages = Math.Max(1, (int)Math.Ceiling(mods.Count / (double)modsPerPage));
            _modPage = Math.Clamp(_modPage, 0, maxModPages - 1);
            int start = _modPage * modsPerPage;
            int end = Math.Min(mods.Count, start + modsPerPage);

            float badgeW = innerW * 0.28f;
            float badgeH = tplH * 0.70f;
            float nameW = innerW - badgeW - pageW * 0.03f;
            float nameX = -innerW * 0.5f + nameW * 0.5f;
            float badgeX = innerW * 0.5f - badgeW * 0.5f;
            float rowY = listStartY;

            for (int i = start; i < end; i++)
            {
                int idx = i;
                var m = mods[i];
                bool sel = i == _selectedMod;

                CreateTextButton(_leftPage.transform, (sel ? "> " : "") + m.Name, sel,
                    new Vector2(nameX, rowY), new Vector2(nameW, rowStep * 0.80f), baseFs * 0.84f,
                    () => { _selectedMod = idx; _setPage = 0; RefreshPages(); });

                CreateTapeButton(_leftPage.transform, "Always On", true,
                    new Vector2(badgeX, rowY), new Vector2(badgeW, badgeH), baseFs * 0.58f, null);

                CreateRuleLine(_leftPage.transform, rowY - rowStep * 0.48f, innerW);
                rowY -= rowStep;
            }

            if (maxModPages > 1)
            {
                DrawPaginator(_leftPage.transform, bottomY + rowStep * 0.90f, pageW, badgeH, baseFs, _modPage, maxModPages,
                    p => { _modPage = p; RefreshPages(); });
            }

            CreateTapeButton(_leftPage.transform, "Back", false,
                new Vector2(0, bottomY), new Vector2(innerW * 0.42f, tplH * 0.84f), baseFs * 0.88f,
                () => CloseModPage(resumeGame: _pausedByUs), InkColor);

            // --- Правая страница: настройки выбранного мода ---
            if (mods.Count == 0)
            {
                CreateText(_rightPage.transform, "No mods loaded", baseFs, SubInkColor, TextAlignmentOptions.Center,
                    Vector2.zero, new Vector2(innerW, 90f));
                return;
            }

            var mod = mods[_selectedMod];
            CreateText(_rightPage.transform, mod.Name, baseFs * 1.15f, InkColor, TextAlignmentOptions.MidlineLeft,
                new Vector2(0f, topY), new Vector2(innerW, baseFs * 1.45f), autoSize: true);

            // Settings слева + автор/версия справа на той же строке (без наложения!)
            CreateTapeStrip(_rightPage.transform, new Vector2(-innerW * 0.28f, subY), new Vector2(innerW * 0.40f, tplH * 0.60f), TapeTabColor);
            CreateText(_rightPage.transform, "Settings", baseFs * 0.72f, InkColor, TextAlignmentOptions.Center,
                new Vector2(-innerW * 0.28f, subY), new Vector2(innerW * 0.40f, tplH * 0.60f));
            CreateText(_rightPage.transform, $"by {mod.Author} v{mod.Version}{(mod.IsPlugin ? " [plugin]" : "")}",
                baseFs * 0.54f, SubInkColor, TextAlignmentOptions.MidlineRight,
                new Vector2(innerW * 0.23f, subY), new Vector2(innerW * 0.50f, tplH * 0.60f), autoSize: true);
            CreateRuleLine(_rightPage.transform, subY - tplH * 0.36f, innerW);

            var settings = GetSettings(mod);
            if (settings.Count == 0)
            {
                CreateText(_rightPage.transform,
                    "Нет настроек Mod Manager\n(добавьте #mm в Description записи MelonPreferences)",
                    baseFs * 0.68f, SubInkColor, TextAlignmentOptions.Center,
                    new Vector2(0, 0), new Vector2(innerW, pageH * 0.22f));
                return;
            }

            float rightSafeBottom = bottomY + rowStep * 0.80f;
            int setPerPage = Math.Clamp((int)Math.Floor((listStartY - rightSafeBottom) / rowStep) + 1, 3, MaxRowsPerPage);

            int maxSetPages = Math.Max(1, (int)Math.Ceiling(settings.Count / (double)setPerPage));
            _setPage = Math.Clamp(_setPage, 0, maxSetPages - 1);
            int sStart = _setPage * setPerPage;
            int sEnd = Math.Min(settings.Count, sStart + setPerPage);

            float ctrlW = innerW * 0.40f;
            float lblW = innerW - ctrlW - pageW * 0.03f;
            float lblX = -innerW * 0.5f + lblW * 0.5f;
            float ctrlCenterX = innerW * 0.5f - ctrlW * 0.5f;
            float sy = listStartY;

            for (int i = sStart; i < sEnd; i++)
            {
                var e = settings[i];
                CreateText(_rightPage.transform, Caption(e), baseFs * 0.74f, InkColor, TextAlignmentOptions.MidlineLeft,
                    new Vector2(lblX, sy), new Vector2(lblW, rowStep * 0.84f), autoSize: true, minFsRatio: 0.78f);
                BuildSettingControl(_rightPage.transform, e, sy, ctrlCenterX, ctrlW, badgeH, baseFs);
                CreateRuleLine(_rightPage.transform, sy - rowStep * 0.48f, innerW);
                sy -= rowStep;
            }

            if (maxSetPages > 1)
            {
                DrawPaginator(_rightPage.transform, bottomY, pageW, badgeH, baseFs, _setPage, maxSetPages,
                    p => { _setPage = p; RefreshPages(); });
            }

            // Кнопка сброса настроек текущего мода (справа вверху, не мешает пагинатору)
            CreateTapeButton(_rightPage.transform, "Reset", false,
                new Vector2(innerW * 0.5f - badgeW * 0.40f, topY), new Vector2(badgeW * 0.80f, badgeH * 0.88f), baseFs * 0.56f,
                () => ResetModSettings(settings), InkColor);
        }

        private void ResetModSettings(List<MelonPreferences_Entry> settings)
        {
            foreach (var e in settings)
            {
                try { e.ResetToDefault(); }
                catch (Exception ex) { LoggerInstance.Warning($"Reset {e.Identifier}: {ex.Message}"); }
            }
            MelonPreferences.Save();
            RefreshPages();
        }

        private void DrawPaginator(Transform parent, float y, float pageW, float btnH, float baseFs, int page, int totalPages, Action<int> onPage)
        {
            bool fast = totalPages > 3;
            float stepX = pageW * 0.13f;
            if (fast)
            {
                CreateTapeButton(parent, "<<", page > 0, new Vector2(-stepX * 2f, y), new Vector2(btnH * 1.15f, btnH), baseFs * 0.68f,
                    () => onPage(Math.Max(0, page - 5)));
            }
            CreateTapeButton(parent, "<", page > 0, new Vector2(-stepX, y), new Vector2(btnH, btnH), baseFs * 0.75f,
                () => { if (page > 0) onPage(page - 1); });

            CreateText(parent, $"{page + 1} / {totalPages}", baseFs * 0.72f, SubInkColor, TextAlignmentOptions.Center,
                new Vector2(0f, y), new Vector2(pageW * 0.15f, btnH), autoSize: true);

            CreateTapeButton(parent, ">", page + 1 < totalPages, new Vector2(stepX, y), new Vector2(btnH, btnH), baseFs * 0.75f,
                () => { if (page + 1 < totalPages) onPage(page + 1); });
            if (fast)
            {
                CreateTapeButton(parent, ">>", page + 1 < totalPages, new Vector2(stepX * 2f, y), new Vector2(btnH * 1.15f, btnH), baseFs * 0.68f,
                    () => onPage(Math.Min(totalPages - 1, page + 5)));
            }
        }

        private void BuildSettingControl(Transform parent, MelonPreferences_Entry e, float y, float centerX, float ctrlW, float btnH, float baseFs)
        {
            object v = e.BoxedValue;

            if (v is bool b)
            {
                float halfW = (ctrlW - ctrlW * 0.08f) * 0.5f;
                float gap = ctrlW * 0.04f;
                CreateTapeButton(parent, "On", b, new Vector2(centerX - halfW * 0.5f - gap, y), new Vector2(halfW, btnH), baseFs * 0.70f,
                    () => { ApplyPref(e, true); RefreshPages(); });
                CreateTapeButton(parent, "Off", !b, new Vector2(centerX + halfW * 0.5f + gap, y), new Vector2(halfW, btnH), baseFs * 0.70f,
                    () => { ApplyPref(e, false); RefreshPages(); });
            }
            else if (v is int iv)
            {
                int step = _shiftHeld ? 10 : 1;
                float arrowW = Math.Min(btnH * 1.05f, ctrlW * 0.24f);
                CreateTapeButton(parent, "<", true, new Vector2(centerX - ctrlW * 0.5f + arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, iv - step); RefreshPages(); });
                CreateText(parent, iv.ToString(), baseFs * 0.78f, InkColor, TextAlignmentOptions.Center,
                    new Vector2(centerX, y), new Vector2(ctrlW - arrowW * 2.2f, btnH), autoSize: true);
                CreateTapeButton(parent, ">", true, new Vector2(centerX + ctrlW * 0.5f - arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, iv + step); RefreshPages(); });
            }
            else if (v is float fv)
            {
                float step = _shiftHeld ? 1.0f : 0.1f;
                float arrowW = Math.Min(btnH * 1.05f, ctrlW * 0.24f);
                CreateTapeButton(parent, "<", true, new Vector2(centerX - ctrlW * 0.5f + arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, (float)Math.Round(fv - step, 2)); RefreshPages(); });
                CreateText(parent, fv.ToString("0.0#"), baseFs * 0.78f, InkColor, TextAlignmentOptions.Center,
                    new Vector2(centerX, y), new Vector2(ctrlW - arrowW * 2.2f, btnH), autoSize: true);
                CreateTapeButton(parent, ">", true, new Vector2(centerX + ctrlW * 0.5f - arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, (float)Math.Round(fv + step, 2)); RefreshPages(); });
            }
            else if (v is double dv)
            {
                double step = _shiftHeld ? 1.0 : 0.1;
                float arrowW = Math.Min(btnH * 1.05f, ctrlW * 0.24f);
                CreateTapeButton(parent, "<", true, new Vector2(centerX - ctrlW * 0.5f + arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, Math.Round(dv - step, 2)); RefreshPages(); });
                CreateText(parent, dv.ToString("0.0#"), baseFs * 0.78f, InkColor, TextAlignmentOptions.Center,
                    new Vector2(centerX, y), new Vector2(ctrlW - arrowW * 2.2f, btnH), autoSize: true);
                CreateTapeButton(parent, ">", true, new Vector2(centerX + ctrlW * 0.5f - arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, Math.Round(dv + step, 2)); RefreshPages(); });
            }
            else if (v != null && v.GetType().IsEnum)
            {
                var vals = Enum.GetValues(v.GetType());
                int idx = Array.IndexOf(vals, v);
                float arrowW = Math.Min(btnH * 1.05f, ctrlW * 0.24f);
                CreateTapeButton(parent, "<", true, new Vector2(centerX - ctrlW * 0.5f + arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, vals.GetValue((idx - 1 + vals.Length) % vals.Length)); RefreshPages(); });
                CreateText(parent, v.ToString(), baseFs * 0.74f, InkColor, TextAlignmentOptions.Center,
                    new Vector2(centerX, y), new Vector2(ctrlW - arrowW * 2.2f, btnH), autoSize: true);
                CreateTapeButton(parent, ">", true, new Vector2(centerX + ctrlW * 0.5f - arrowW * 0.5f, y), new Vector2(arrowW, btnH), baseFs * 0.75f,
                    () => { ApplyPref(e, vals.GetValue((idx + 1) % vals.Length)); RefreshPages(); });
            }
        }

        private void CreateTextButton(Transform parent, string text, bool selected, Vector2 pos, Vector2 size, float fontSize, Action onClick)
        {
            var go = UnityEngine.Object.Instantiate(_btnTemplate, parent);
            go.SetActive(true);
            StripNonTextScripts(go);
            SetButtonText(go, text);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;

            var img = go.GetComponent<Image>();
            if (img != null) img.color = selected ? new Color(0.86f, 0.82f, 0.72f, 0.45f) : new Color(1f, 1f, 1f, 0.01f);

            foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true))
            {
                tmp.fontSize = fontSize;
                tmp.color = InkColor;
                tmp.alignment = TextAlignmentOptions.MidlineLeft;
                tmp.enableAutoSizing = false;
            }

            RebindButton(go, onClick);
        }

        private void ApplyPref(MelonPreferences_Entry e, object nv)
        {
            try
            {
                e.BoxedValue = nv;
                MelonPreferences.Save();
            }
            catch (Exception ex) { LoggerInstance.Warning($"Pref {e.Identifier}: {ex.Message}"); }
        }

        // ------------------------------------------------------------ UI-хелперы (клонирование стиля игры)

        private void FindVanillaDarkTape()
        {
            if (_darkTapeSprite != null) return;
            if (_pmc != null && _pmc.optionsMenu != null)
            {
                foreach (var b in _pmc.optionsMenu.GetComponentsInChildren<Button>(true))
                {
                    if (b == null) continue;
                    var img = b.GetComponent<Image>();
                    var tmp = b.GetComponentInChildren<TMP_Text>(true);
                    string t = tmp != null ? (tmp.text ?? "").Trim() : "";
                    if (img != null && img.sprite != null && (t == "<" || t == ">" || t == "Вкл" || t == "On"))
                    {
                        _darkTapeSprite = img.sprite;
                        // Если сам спрайт уже тёмный (r/g/b ~ white tint), оставляем его родной цвет
                        _darkTapeColor = (img.color.r + img.color.g + img.color.b) < 1.5f
                            ? img.color
                            : new Color(0.25f, 0.25f, 0.25f, 0.96f);
                        return;
                    }
                }
            }
            // Запасной нейтрально-серый текстурный спрайт (чтобы бежевый скотч не давал коричневый оттенок)
            var tex = new Texture2D(64, 32, TextureFormat.RGBA32, false);
            var pixels = new Color[64 * 32];
            for (int i = 0; i < pixels.Length; i++)
            {
                float n = ((i * 37) % 13) * 0.004f;
                pixels[i] = new Color(0.95f - n, 0.95f - n, 0.95f - n, 1f);
            }
            tex.SetPixels(pixels);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            _darkTapeSprite = Sprite.Create(tex, new Rect(0, 0, 64, 32), new Vector2(0.5f, 0.5f));
            _darkTapeSprite.hideFlags = HideFlags.HideAndDontSave;
        }

        private void CreateTapeButton(Transform parent, string text, bool activeStyle, Vector2 pos, Vector2 size, float fontSize, Action onClick, Color? customTextColor = null)
        {
            var go = UnityEngine.Object.Instantiate(_btnTemplate, parent);
            go.SetActive(true);
            StripNonTextScripts(go);
            SetButtonText(go, text);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;

            var img = go.GetComponent<Image>();
            if (img != null)
            {
                if (activeStyle)
                {
                    if (_darkTapeSprite != null) img.sprite = _darkTapeSprite;
                    img.color = _darkTapeColor;
                }
                else
                {
                    img.color = TapeInactiveColor;
                }
            }

            foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true))
            {
                tmp.fontSize = fontSize;
                tmp.color = customTextColor ?? (activeStyle ? Color.white : new Color(0.96f, 0.94f, 0.89f, 0.95f));
                tmp.enableAutoSizing = false;
            }

            var btn = go.GetComponent<Button>();
            if (btn != null)
            {
                // Отключаем ColorTint, чтобы Button не перекрашивал скотч в блёклый цвет
                btn.transition = Selectable.Transition.None;
                if (onClick != null)
                {
                    RebindButton(go, onClick);
                }
                else
                {
                    UnityEngine.Object.Destroy(btn);
                }
            }
        }

        private void CreateTapeStrip(Transform parent, Vector2 pos, Vector2 size, Color color)
        {
            var go = UnityEngine.Object.Instantiate(_btnTemplate, parent);
            go.SetActive(true);
            StripNonTextScripts(go);
            var btn = go.GetComponent<Button>();
            if (btn != null) UnityEngine.Object.Destroy(btn);
            SetButtonText(go, "");

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;

            var img = go.GetComponent<Image>();
            if (img != null) { img.color = color; img.raycastTarget = false; }
        }

        private void CreateRuleLine(Transform parent, float y, float width)
        {
            var go = new GameObject("MM_Rule");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(width, 2f);
            var img = go.AddComponent<Image>();
            img.color = RuleLineColor;
            img.raycastTarget = false;
        }

        private void CreateText(Transform parent, string text, float fontSize, Color color, TextAlignmentOptions align, Vector2 pos, Vector2 size, bool autoSize = false, float minFsRatio = 0.55f)
        {
            var go = new GameObject("MM_Text");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (_gameFont != null) tmp.font = _gameFont;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.enableAutoSizing = autoSize;
            if (autoSize)
            {
                tmp.fontSizeMin = Math.Max(12f, fontSize * minFsRatio);
                tmp.fontSizeMax = fontSize;
            }
            tmp.color = color;
            tmp.alignment = align;
            tmp.enableWordWrapping = true;
            tmp.raycastTarget = false;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        private static void StripNonTextScripts(GameObject go)
        {
            // Удаляем скрипты локализации/кастомные контроллеры с клона, оставляя Button, Image и TMP_Text
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                if (mb.TryCast<Button>() != null || mb.TryCast<Image>() != null || mb.TryCast<TMP_Text>() != null || mb.TryCast<Text>() != null)
                    continue;
                UnityEngine.Object.Destroy(mb);
            }
        }

        private static void SetButtonText(GameObject go, string s)
        {
            foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true)) tmp.text = s;
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = s;
        }

        private static void RebindButton(GameObject go, Action onClick)
        {
            var btn = go.GetComponent<Button>();
            if (btn == null) return;
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener((UnityAction)onClick);
            btn.interactable = true;
        }

        // ------------------------------------------------------------ дамп UI (F9)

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

        // ------------------------------------------------------------ данные модов и настроек

        private class ModInfo
        {
            public string Name, Author, Version;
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
                    if (t == typeof(bool) || t == typeof(int) || t == typeof(float) || t == typeof(double) || t.IsEnum)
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
    }
}
