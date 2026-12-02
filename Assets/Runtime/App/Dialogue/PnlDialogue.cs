using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Yuki.Dialogue
{
    public sealed class PnlDialogue : BasePanel
    {
        private static readonly Color Accent = new(.47f, .9f, 1f);
        private static readonly Color Surface = new(.07f, .12f, .19f, .98f);
        private static readonly Color Backdrop = new(0f, 0f, 0f, .45f);

        [SerializeField] private Font font;

        private Canvas _canvas;
        private Font _resolvedFont;
        private RectTransform _root;
        private Image _portrait;
        private Text _speaker;
        private Text _line;
        private RectTransform _choices;

        public override void Init(Camera uiCamera)
        {
            base.Init(uiCamera);
            _canvas = transform.Find("Canvas").GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = short.MaxValue - 1;
            _canvas.enabled = false;

            var scaler = _canvas.GetComponent<CanvasScaler>();
            if (!scaler) scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;

            if (!_canvas.GetComponent<GraphicRaycaster>())
                _canvas.gameObject.AddComponent<GraphicRaycaster>();

            _resolvedFont = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildLayout();
        }

        public override void OnShow(BasePanelArg arg = null)
        {
            DialogueManager.AttachPanel(this);
        }

        internal void Begin()
        {
            _canvas.sortingOrder = short.MaxValue - 1;
            _canvas.enabled = true;
        }

        internal void ShowNode(string speaker, Sprite portrait, string line,
            IReadOnlyList<string> choices, Action<int> onSelect)
        {
            _portrait.sprite = portrait;
            _portrait.gameObject.SetActive(portrait != null);
            _speaker.text = speaker ?? string.Empty;
            _line.text = line ?? string.Empty;

            float left = portrait ? 140f : 24f;
            Stretch(_speaker.rectTransform, new Vector2(0, .79f), Vector2.one, new Vector2(left, 0), new Vector2(-24, -12));
            Stretch(_line.rectTransform, new Vector2(0, .24f), new Vector2(1, .79f), new Vector2(left, 0), new Vector2(-24, 0));

            ClearChoices();
            if (choices == null || choices.Count == 0)
            {
                AddChoice("继续", -1, onSelect, fullWidth: false);
            }
            else
            {
                for (int i = 0; i < choices.Count; i++)
                    AddChoice(choices[i], i, onSelect, fullWidth: choices.Count > 1);
            }
        }

        internal void End()
        {
            ClearChoices();
            if (_canvas) _canvas.enabled = false;
        }

        public override void OnClose()
        {
            End();
            DialogueManager.DetachPanel(this);
        }

        private void OnDestroy()
        {
            End();
            DialogueManager.DetachPanel(this);
        }

        private void BuildLayout()
        {
            _root = RectUnder(_canvas.transform, "Dialogue Root");
            Stretch(_root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var bg = ImageUnder(_root, "Backdrop", Backdrop, raycast: true);
            Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var box = ImageUnder(_root, "Dialogue Box", Surface, raycast: true).rectTransform;
            Stretch(box, new Vector2(.08f, .06f), new Vector2(.92f, .43f), Vector2.zero, Vector2.zero);

            _portrait = ImageUnder(box, "Portrait", Color.white);
            Place(_portrait.rectTransform, new Vector2(0, .5f), new Vector2(72, 0), new Vector2(100, 120));
            _portrait.preserveAspect = true;

            _speaker = TextUnder(box, "Speaker", 24, TextAnchor.UpperLeft);
            _speaker.color = Accent;

            _line = TextUnder(box, "Line", 24, TextAnchor.UpperLeft);

            _choices = RectUnder(box, "Choices");
            Stretch(_choices, Vector2.zero, Vector2.one, new Vector2(24, 16), new Vector2(-24, -16));
            var layout = _choices.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.LowerRight;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;
        }

        private void ClearChoices()
        {
            if (!_choices) return;
            for (int i = _choices.childCount - 1; i >= 0; i--)
            {
                var child = _choices.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

        private void AddChoice(string label, int index, Action<int> onSelect, bool fullWidth)
        {
            var image = ImageUnder(_choices, index < 0 ? "Continue" : $"Choice {index}", Accent, raycast: true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => onSelect?.Invoke(index));

            var text = TextUnder(image.transform, "Label", 20, TextAnchor.MiddleCenter);
            text.text = label;
            text.color = Surface;
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));

            var item = button.gameObject.AddComponent<LayoutElement>();
            item.preferredWidth = fullWidth ? Mathf.Max(180f, _root.rect.width * .78f) : 132f;
            item.preferredHeight = 40f;
        }

        private Text TextUnder(Transform parent, string name, int size, TextAnchor alignment)
        {
            var text = RectUnder(parent, name).gameObject.AddComponent<Text>();
            text.font = _resolvedFont;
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
}
