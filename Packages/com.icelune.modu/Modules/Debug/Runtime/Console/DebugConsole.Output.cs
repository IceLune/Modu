#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Modu.Diagnostics
{
    public sealed partial class DebugConsole
    {
        private const int RowHeight = 27;
        private readonly List<TMP_Text> _lines = new();
        private readonly List<DebugConsoleSession.Line> _visible = new();
        private GameObject _details;
        private TMP_Text _detailText;
        private TMP_Text _status;
        private ScrollRect _scroll;

        private void BuildOutput(RectTransform body, Color accent)
        {
            Label("Header", body, 1, 1, -39, -4, 18, accent).text = "CONSOLE     /     help    ·    Tab    ·    ↑ ↓    ·    Esc";
            var summary = Label("Performance", body, 1, 1, -39, -4, 17, accent);
            summary.alignment = TextAlignmentOptions.Right;
            summary.rectTransform.offsetMax = new Vector2(-260, -4);
            var hud = Rect("Stats", _overlay.transform, 1, 1, -125, -16, 0);
            hud.anchorMin = Vector2.one;
            hud.offsetMin = new Vector2(-255, -125);
            hud.offsetMax = new Vector2(-16, -16);
            var background = hud.gameObject.AddComponent<Image>();
            background.color = new Color32(12, 19, 29, 215);
            background.raycastTarget = false;
            _stats = new DebugStats(summary, Label("Metrics", hud, 0, 1, 0, 0, 19, accent));
            hud.gameObject.SetActive(false);

            HeaderButton(body, "复制输出", 132, () => GUIUtility.systemCopyBuffer = _session.CopyOutput());
            HeaderButton(body, "清空", 16, _session.Clear);
            _output = Rect("Output", body, 0, 1, 84, -45, 0);
            _status = Label("Position", body, 0, 0, 47, 79, 16, accent);
            _status.alignment = TextAlignmentOptions.Right;
        }

        private void Refresh()
        {
            _version = _session.Version;
            _session.Scroll(0, _rows);
            var count = Mathf.Min(_rows, _session.Count - _session.Offset);
            _status.text = _session.Offset == 0 ? string.Empty : $"↓ {_session.Offset} 条";
            _visible.Clear();
            while (_lines.Count < count)
            {
                var index = _lines.Count;
                var y = index * RowHeight;
                var text = Label("Line", _output, 0, 0, y, y + RowHeight, 18, Color.white);
                text.raycastTarget = true;
                text.overflowMode = TextOverflowModes.Ellipsis;
                AddButton(text, () => ShowDetails(index));
                _lines.Add(text);
            }
            for (var i = 0; i < _lines.Count; i++)
            {
                var text = _lines[i];
                if (text.gameObject.activeSelf != (i < count))
                    text.gameObject.SetActive(i < count);
                if (i >= count)
                    continue;
                var line = _session.FromBottom(i + _session.Offset);
                _visible.Add(line);
                var display = line.Display;
                if (display.Length > 256)
                    display = display[..256] + "…";
                text.text = display.Replace('\n', ' ').Replace('\r', ' ');
                text.color = line.Log?.Type switch
                {
                    LogType.Log => new Color32(175, 194, 214, 255),
                    LogType.Warning => new Color32(255, 202, 106, 255),
                    LogType.Error or LogType.Exception or LogType.Assert => new Color32(255, 130, 130, 255),
                    _ when line.Error => new Color32(255, 130, 130, 255),
                    _ when line.Text.StartsWith("> ", System.StringComparison.Ordinal) => new Color32(115, 224, 201, 255),
                    _ => Color.white
                };
            }
        }

        private void BuildDetails(RectTransform body, Color accent)
        {
            var panel = Rect("Details", body, 0, 1, 6, 0, 0);
            _details = panel.gameObject;
            _details.AddComponent<Image>().color = new Color32(12, 19, 29, 255);
            Label("Title", panel, 1, 1, -40, -4, 18, accent).text = "详情     /     Esc 返回";
            HeaderButton(panel, "复制详情", 132, () => GUIUtility.systemCopyBuffer = _detailText.text);
            HeaderButton(panel, "返回", 16, HideDetails);
            var viewport = Rect("Viewport", panel, 0, 1, 10, -46, 0);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            _detailText = Label("Stack", viewport, 1, 1, 0, 0, 18, Color.white);
            _detailText.rectTransform.pivot = Vector2.up;
            _detailText.alignment = TextAlignmentOptions.TopLeft;
            _detailText.enableWordWrapping = true;
            _detailText.overflowMode = TextOverflowModes.Overflow;
            var fitter = _detailText.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _scroll.viewport = viewport;
            _scroll.content = _detailText.rectTransform;
            _scroll.horizontal = false;
            _scroll.scrollSensitivity = 35;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _details.SetActive(false);
        }

        private void ShowDetails(int index)
        {
            // 点击事件到达时可能已有新日志入队，始终打开屏幕上显示的记录。
            if (index >= _visible.Count)
                return;
            _detailText.text = _visible[index].Detail;
            _input.DeactivateInputField();
            _details.SetActive(true);
            _scroll.StopMovement();
            _scroll.verticalNormalizedPosition = 1;
        }

        private void HideDetails()
        {
            _details.SetActive(false);
            _detailText.text = string.Empty;
            _input.ActivateInputField();
        }

        private void HeaderButton(Transform parent, string caption, int right, UnityAction action)
        {
            var rect = Rect(caption, parent, 1, 1, -38, -6, 0);
            rect.anchorMin = Vector2.one;
            rect.offsetMin = new Vector2(-right - 106, -38);
            rect.offsetMax = new Vector2(-right, -6);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color32(45, 66, 82, 255);
            AddButton(image, action);
            var label = Label("Caption", rect, 0, 1, 0, 0, 16, Color.white);
            label.alignment = TextAlignmentOptions.Center;
            label.text = caption;
        }

        private static void AddButton(Graphic graphic, UnityAction action)
        {
            var button = graphic.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(action);
        }
    }
}
#endif
