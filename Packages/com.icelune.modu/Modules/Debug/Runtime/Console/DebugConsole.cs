#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Modu.Diagnostics
{
    /// <summary>仅开发构建创建。输入先于默认 Update 处理，界面首次展开时创建。</summary>
    [DefaultExecutionOrder(-10000)]
    public sealed partial class DebugConsole : MonoBehaviour
    {
        private readonly List<string> _choices = new();
        private DebugService _service;
        private DebugConsoleSession _session;
        private DebugSettings _settings;
        private GameObject _overlay;
        private GameObject _previous;
        private GameObject _fallback;
        private TMP_InputField _input;
        private RectTransform _output;
        private GameObject _shield;
        private DebugStats _stats;
        private TMP_Text _hint;
        private Font _systemFont;
        private TMP_FontAsset _font;
        private int _selection = -1;
        private int _version = -1;
        private int _revision;
        private int _rows;
        private int _submitted = -1;
        private bool _restore;

        internal void Initialize(DebugService service, DebugSettings settings)
        {
            _service = service;
            _settings = settings;
            _session = new DebugConsoleSession(service, settings);
        }

        private void Update()
        {
            if (_service == null)
                return;
            if (Input.GetKeyDown(_settings.ConsoleKey))
            {
                if (_service.IsConsoleOpen)
                    Close();
                else
                    Open();
                return;
            }
            if (!_service.IsConsoleOpen)
                return;
            if (_details.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                    HideDetails();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }
            if (_fallback && _fallback.activeSelf && EventSystem.current &&
                EventSystem.current.gameObject != _fallback)
                _fallback.SetActive(false);
            if (!EventSystem.current)
                EnsureEventSystem();
            if (_revision != _service.Revision)
                Suggest(_input.text);
        }

        // TMP 先处理当前帧的光标移动，随后再替换历史输入并定位到末尾。
        private void Navigate()
        {
            if (Input.compositionString.Length != 0)
                return;
            if (Input.GetKeyDown(KeyCode.UpArrow))
                SetInput(_session.Browse(_input.text, -1));
            if (Input.GetKeyDown(KeyCode.DownArrow))
                SetInput(_session.Browse(_input.text, 1));
            if (Input.GetKeyDown(KeyCode.Tab))
                CompleteWord(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            if (Input.GetKeyDown(KeyCode.L) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                _session.Clear();
            var scroll = (int)Input.mouseScrollDelta.y;
            if (Input.GetKeyDown(KeyCode.PageUp))
                scroll = _rows;
            if (Input.GetKeyDown(KeyCode.PageDown))
                scroll = -_rows;
            if (scroll != 0)
            {
                _session.Scroll(scroll, _rows);
                Refresh();
            }
        }

        private void LateUpdate()
        {
            if (_restore)
            {
                _restore = false;
                if (_previous && _previous.activeInHierarchy && EventSystem.current)
                    EventSystem.current.SetSelectedGameObject(_previous);
                _previous = null;
            }
            if (_service == null)
                return;
            if (_session.StatsVisible && !_overlay)
                Build();
            if (_overlay && (_overlay.activeSelf || _session.StatsVisible))
            {
                _stats.Tick(_service.IsConsoleOpen, _session.StatsVisible);
                var visible = _service.IsConsoleOpen || _session.StatsVisible;
                if (_overlay.activeSelf != visible)
                    _overlay.SetActive(visible);
            }
            if (!_service.IsConsoleOpen || _details.activeSelf)
                return;
            Navigate();
            if (!_input.isFocused && EventSystem.current)
            {
                EventSystem.current.SetSelectedGameObject(_input.gameObject);
                _input.ActivateInputField();
            }
            var rows = Mathf.Max(1, Mathf.FloorToInt(_output.rect.height / RowHeight));
            if (_version == _session.Version && rows == _rows)
                return;
            _rows = rows;
            Refresh();
        }

        private void CompleteWord(bool reverse)
        {
            if (_choices.Count == 0)
                return;
            if (_selection < 0)
                _selection = reverse ? _choices.Count - 1 : 0;
            else
                _selection = (_selection + (reverse ? -1 : 1) + _choices.Count) % _choices.Count;

            var value = _choices[_selection] + " ";
            _input.SetTextWithoutNotify(value);
            _input.MoveTextEnd(false);
            if (_choices.Count == 1)
                Suggest(value);
            else
                ShowCandidates(value, new List<string>());
        }

        private void Suggest(string value)
        {
            _revision = _service.Revision;
            _selection = -1;
            ShowCandidates(value, _choices);
        }

        private void ShowCandidates(string value, List<string> choices)
        {
            var usage = _service.Complete(value, choices, out var start);
            var labels = new List<string>();
            for (var i = 0; i < Mathf.Min(8, choices.Count); i++)
                labels.Add(choices[i][start..]);
            if (usage.Length > 0)
                labels.Add(usage);
            _hint.text = string.Join("     ", labels);
        }

        private void SetInput(string value)
        {
            _input.SetTextWithoutNotify(value);
            _input.MoveTextEnd(false);
            Suggest(value);
        }

        private void Submit(string value)
        {
            if (_submitted == Time.frameCount || !_service.IsConsoleOpen || Input.compositionString.Length > 0)
                return;
            _submitted = Time.frameCount;
            SetInput(string.Empty);
            _session.Submit(value);
        }

        private void EnsureEventSystem()
        {
            if (EventSystem.current)
                return;
            if (!_fallback)
            {
                _fallback = new GameObject("Console Events", typeof(EventSystem), typeof(StandaloneInputModule));
                _fallback.transform.SetParent(transform, false);
            }
            _fallback.SetActive(true);
        }

        public void Open()
        {
            if (_service.IsConsoleOpen)
                return;
            EnsureEventSystem();
            _previous = EventSystem.current.currentSelectedGameObject;
            _restore = false;
            if (!_overlay)
                Build();
            _shield.SetActive(true);
            _overlay.SetActive(true);
            _service.IsConsoleOpen = true;
            EventSystem.current.SetSelectedGameObject(_input.gameObject);
            _input.ActivateInputField();
            Suggest(_input.text);
        }

        public void Close()
        {
            if (_service == null || !_service.IsConsoleOpen)
                return;
            _service.IsConsoleOpen = false;
            _details.SetActive(false);
            _shield.SetActive(false);
            _overlay.SetActive(_session.StatsVisible);
            if (_fallback)
                _fallback.SetActive(false);
            _restore = true;
        }

        private void OnDisable() => Close();

        private void OnDestroy()
        {
            _session?.Dispose();
            if (!_systemFont)
                return;
            if (_font)
            {
                foreach (var texture in _font.atlasTextures)
                    Destroy(texture);
                Destroy(_font.material);
                Destroy(_font);
            }
            Destroy(_systemFont);
        }

        private void Build()
        {
            _font = _settings.Font;
            if (!_font)
            {
                foreach (var path in Font.GetPathsToOSFonts())
                {
                    if (!path.EndsWith("msyh.ttc", System.StringComparison.OrdinalIgnoreCase) &&
                        !path.EndsWith("PingFang.ttc", System.StringComparison.OrdinalIgnoreCase) &&
                        !path.EndsWith("NotoSansCJK-Regular.ttc", System.StringComparison.OrdinalIgnoreCase))
                        continue;
                    _systemFont = new Font(path);
                    _font = TMP_FontAsset.CreateFontAsset(_systemFont);
                    break;
                }
            }
            _overlay = new GameObject("Overlay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _overlay.SetActive(false);
            _overlay.transform.SetParent(transform, false);
            var canvas = _overlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var scaler = _overlay.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 900);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var shield = Rect("Input Blocker", _overlay.transform, 0, 1, 0, 0, 0);
            _shield = shield.gameObject;
            _shield.SetActive(false);
            shield.gameObject.AddComponent<Image>().color = Color.clear;
            var body = Rect("Console", shield, 0.58f, 1, 0, 0, 0);
            body.gameObject.AddComponent<Image>().color = new Color32(12, 19, 29, 243);
            var accent = new Color32(115, 224, 201, 255);
            BuildOutput(body, accent);
            _hint = Label("Hints", body, 0, 0, 47, 79, 17, new Color32(171, 188, 210, 255));
            var field = Rect("Command", body, 0, 0, 0, 46, 0);
            var background = field.gameObject.AddComponent<Image>();
            background.color = new Color32(28, 44, 58, 255);
            Label("Prompt", field, 0, 1, 0, 0, 22, accent).text = ">";
            var viewport = Rect("Viewport", field, 0, 1, 0, 0, 44);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = Label("Text", viewport, 0, 1, 0, 0, 21, Color.white);
            text.overflowMode = TextOverflowModes.Overflow;
            _input = field.gameObject.AddComponent<TMP_InputField>();
            _input.targetGraphic = background;
            _input.textViewport = viewport;
            _input.textComponent = text;
            _input.richText = false;
            _input.navigation = new Navigation { mode = Navigation.Mode.None };
            _input.onFocusSelectAll = false;
            _input.restoreOriginalTextOnEscape = false;
            _input.characterLimit = 512;
            _input.onValidateInput = (_, _, c) => c is '\t' or '\r' or '\n' ||
                _settings.ConsoleKey == KeyCode.BackQuote && c is '~' or '\u0060' ? '\0' : c;
            _input.onValueChanged.AddListener(Suggest);
            _input.onSubmit.AddListener(Submit);
            var grip = Rect("Resize", body, 0, 0, -6, 6, 0);
            grip.gameObject.AddComponent<Image>().color = new Color32(75, 113, 123, 225);
            grip.gameObject.AddComponent<DebugResizeHandle>();
            BuildDetails(body, accent);
        }

        private TMP_Text Label(string title, Transform parent, float min, float max, float bottom, float top,
            float size, Color color)
        {
            var text = Rect(title, parent, min, max, bottom, top, 18).gameObject.AddComponent<TextMeshProUGUI>();
            if (_font)
                text.font = _font;
            text.fontSize = size;
            text.color = color;
            text.richText = false;
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Truncate;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            return text;
        }

        private static RectTransform Rect(string title, Transform parent, float min, float max,
            float bottom, float top, float padding)
        {
            var rect = (RectTransform)new GameObject(title, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0, min);
            rect.anchorMax = new Vector2(1, max);
            rect.offsetMin = new Vector2(padding, bottom);
            rect.offsetMax = new Vector2(-padding, top);
            return rect;
        }
    }
}
#endif
