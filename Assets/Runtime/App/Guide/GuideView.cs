using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Yuki.Guide
{
    internal sealed class GuideView : IDisposable
    {
        private static readonly Color Accent = new(.47f, .9f, 1f);
        private static readonly Color Surface = new(.07f, .12f, .19f, .98f);
        private static readonly Color Shade = new(0f, 0f, 0f, .65f);
        private readonly RectTransform _root;
        private readonly Image[] _shade = new Image[4];
        private readonly Image[] _border = new Image[4];
        private readonly Vector3[] _corners = new Vector3[4];
        private readonly GuideRaycaster _raycaster;
        private readonly Image _holeGuard;
        private readonly Text _hint;
        private readonly RectTransform _dialogue;
        private readonly Image _portrait;
        private readonly Text _speaker;
        private readonly Text _line;
        private readonly RectTransform _choices;
        private readonly Button _skip;
        private readonly Font _font;
        private readonly bool _forced;
        private object _owner;
        private Button _target;

        public GuideView(Canvas canvas, GuideMode mode, Font font, Action skip)
        {
            _forced = mode == GuideMode.Forced;
            _root = RectUnder(canvas.transform, "Guide Overlay");
            Stretch(_root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _font = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            for (int i = 0; i < 4; i++) _shade[i] = ImageUnder(_root, "Input Mask", Shade, _forced);
            _holeGuard = ImageUnder(_root, "Target Raycast Guard", Color.clear, _forced);
            _raycaster = canvas.GetComponent<GuideRaycaster>();
            _raycaster.Hole = _holeGuard.gameObject;
            for (int i = 0; i < 4; i++) _border[i] = ImageUnder(_root, "Focus Border", Accent);

            _hint = TextUnder(_root, "Hint", 26, TextAnchor.MiddleCenter);
            var hintBackdrop = _hint.gameObject.AddComponent<Outline>();
            hintBackdrop.effectColor = Color.black;
            hintBackdrop.effectDistance = new Vector2(2, -2);
            Stretch(_hint.rectTransform, new Vector2(.08f, 1f), new Vector2(.92f, 1f),
                new Vector2(0, -100), new Vector2(0, -54));

            _dialogue = ImageUnder(_root, "Dialogue", Surface, _forced).rectTransform;
            Stretch(_dialogue, new Vector2(.08f, .06f), new Vector2(.92f, .43f), Vector2.zero, Vector2.zero);
            _portrait = ImageUnder(_dialogue, "Portrait", Color.white);
            Place(_portrait.rectTransform, new Vector2(0, .5f), new Vector2(72, 0), new Vector2(100, 120));
            _portrait.preserveAspect = true;
            _speaker = TextUnder(_dialogue, "Speaker", 24, TextAnchor.UpperLeft);
            _speaker.color = Accent;
            _line = TextUnder(_dialogue, "Line", 24, TextAnchor.UpperLeft);
            _choices = RectUnder(_dialogue, "Choices");
            Stretch(_choices, Vector2.zero, Vector2.one, new Vector2(24, 16), new Vector2(-24, -16));
            var layout = _choices.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8;
            layout.childAlignment = TextAnchor.LowerRight;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;

            _skip = ButtonUnder(_root, "Skip Guide", "跳过引导", skip);
            Place((RectTransform)_skip.transform, Vector2.one, new Vector2(-78, -37), new Vector2(132, 46));
            _dialogue.gameObject.SetActive(false);
            _skip.gameObject.SetActive(false);
        }

        public void ShowClick(object owner, Button target, string hint)
        {
            _owner = owner;
            _target = target;
            _hint.text = hint;
        }

        public void ShowDialogue(object owner, string speaker, string line, Sprite portrait,
            IReadOnlyList<string> choices, Action<int> advance)
        {
            _owner = owner;
            _target = null;
            _hint.text = string.Empty;
            _dialogue.gameObject.SetActive(true);
            _portrait.sprite = portrait;
            _portrait.gameObject.SetActive(portrait != null);
            _speaker.text = speaker;
            _line.text = line;
            float left = portrait ? 140 : 24;
            Stretch(_speaker.rectTransform, new Vector2(0, .79f), Vector2.one, new Vector2(left, 0), new Vector2(-24, -12));
            Stretch(_line.rectTransform, new Vector2(0, .24f), new Vector2(1, .79f), new Vector2(left, 0), new Vector2(-24, 0));
            for (int i = _choices.childCount - 1; i >= 0; i--)
            {
                var obsolete = _choices.GetChild(i).gameObject;
                obsolete.SetActive(false);
                UnityEngine.Object.Destroy(obsolete);
            }
            if (choices == null) AddChoice("继续", -1, advance, false);
            else
                for (int i = 0; i < choices.Count; i++) AddChoice(choices[i], i, advance, true);
        }

        public void Clear(object owner)
        {
            if (_owner != owner) return;
            _owner = null;
            _target = null;
            _hint.text = string.Empty;
            _dialogue.gameObject.SetActive(false);
        }

        public void Refresh(bool canSkip)
        {
            Rect screen = _root.rect;
            bool hasTarget = TryGetTargetBounds(screen, out Rect hole);
            _raycaster.Target = hasTarget && _forced ? _target.gameObject : null;
            _holeGuard.enabled = _raycaster.Target != null;
            if (hasTarget) SetBounds(_holeGuard.rectTransform, hole);
            _skip.gameObject.SetActive(_forced && canSkip);
            if (_forced)
            {
                if (hasTarget)
                {
                    SetBounds(_shade[0].rectTransform, Rect.MinMaxRect(screen.xMin, screen.yMin, hole.xMin, screen.yMax));
                    SetBounds(_shade[1].rectTransform, Rect.MinMaxRect(hole.xMax, screen.yMin, screen.xMax, screen.yMax));
                    SetBounds(_shade[2].rectTransform, Rect.MinMaxRect(hole.xMin, screen.yMin, hole.xMax, hole.yMin));
                    SetBounds(_shade[3].rectTransform, Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, screen.yMax));
                }
                else SetBounds(_shade[0].rectTransform, screen);
            }
            for (int i = 0; i < 4; i++)
            {
                _shade[i].enabled = _forced && (hasTarget || i == 0);
                _border[i].enabled = hasTarget;
            }
            if (!hasTarget) return;
            const float width = 3f;
            SetBounds(_border[0].rectTransform, Rect.MinMaxRect(hole.xMin - width, hole.yMin, hole.xMin, hole.yMax));
            SetBounds(_border[1].rectTransform, Rect.MinMaxRect(hole.xMax, hole.yMin, hole.xMax + width, hole.yMax));
            SetBounds(_border[2].rectTransform, Rect.MinMaxRect(hole.xMin - width, hole.yMin - width, hole.xMax + width, hole.yMin));
            SetBounds(_border[3].rectTransform, Rect.MinMaxRect(hole.xMin - width, hole.yMax, hole.xMax + width, hole.yMax + width));
        }

        private bool TryGetTargetBounds(Rect screen, out Rect bounds)
        {
            bounds = default;
            if (!_target || !_target.isActiveAndEnabled || !_target.IsInteractable()) return false;
            var rect = (RectTransform)_target.transform;
            var canvas = rect.GetComponentInParent<Canvas>()?.rootCanvas;
            if (!canvas || canvas.targetDisplay != 0) return false;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            rect.GetWorldCorners(_corners);
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in _corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, point, null, out var local)) return false;
                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }
            min = Vector2.Max(min, screen.min);
            max = Vector2.Min(max, screen.max);
            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return bounds.width > 0 && bounds.height > 0;
        }

        public void Dispose()
        {
            if (_raycaster)
            {
                _raycaster.Hole = null;
                _raycaster.Target = null;
            }
            if (!_root) return;
            _root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_root.gameObject);
        }

        private void AddChoice(string label, int index, Action<int> advance, bool fullWidth)
        {
            var button = ButtonUnder(_choices, index < 0 ? "Continue" : $"Choice {index}", label, () => advance(index));
            var item = button.gameObject.AddComponent<LayoutElement>();
            item.preferredWidth = fullWidth ? Mathf.Max(180, _root.rect.width * .78f) : 132;
            item.preferredHeight = 40;
        }

        private Button ButtonUnder(Transform parent, string name, string label, Action onClick)
        {
            var image = ImageUnder(parent, name, Accent, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => onClick());
            var text = TextUnder(image.transform, "Label", 20, TextAnchor.MiddleCenter);
            text.color = Surface;
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));
            return button;
        }

        private Text TextUnder(Transform parent, string name, int size, TextAnchor alignment)
        {
            var text = RectUnder(parent, name).gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = size;
            text.color = Color.white;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = size;
            return text;
        }

        private static Image ImageUnder(Transform parent, string name, Color color, bool raycast = false)
        {
            var image = RectUnder(parent, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static RectTransform RectUnder(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void SetBounds(RectTransform rect, Rect bounds) =>
            Place(rect, new Vector2(.5f, .5f), bounds.center, bounds.size);

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }
    }

    internal sealed class GuideRaycaster : GraphicRaycaster
    {
        private readonly List<RaycastResult> _hits = new();
        private bool _lookingThrough;
        internal GameObject Hole { get; set; }
        internal GameObject Target { get; set; }

        public override void Raycast(PointerEventData eventData, List<RaycastResult> results)
        {
            if (_lookingThrough) return;
            int start = results.Count;
            base.Raycast(eventData, results);
            if (!Target || results.Count == start || results[start].gameObject != Hole) return;
            var events = EventSystem.current;
            if (!events) return;
            // Check the normal UI hit through the hole. A popup over the target must stay blocked.
            _lookingThrough = true;
            try
            {
                events.RaycastAll(eventData, _hits);
                if (_hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(_hits[0].gameObject) == Target)
                    results.RemoveRange(start, results.Count - start);
            }
            finally
            {
                _hits.Clear();
                _lookingThrough = false;
            }
        }
    }
}
