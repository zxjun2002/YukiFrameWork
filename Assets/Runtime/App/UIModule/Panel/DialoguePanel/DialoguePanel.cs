using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Yuki.Dialogue
{
    public sealed partial class DialoguePanel : BasePanel<DialoguePanelBinder>
    {
        public override void Init(Camera uiCamera)
        {
            base.Init(uiCamera);
            Binder.Canvas_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Binder.Canvas_Canvas.sortingOrder = short.MaxValue - 1;
            Binder.Canvas_Canvas.enabled = false;

            var scaler = Binder.Canvas_Canvas.GetComponent<CanvasScaler>();
            if (!scaler) scaler = Binder.Canvas_Canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;

            if (!Binder.Canvas_Canvas.GetComponent<GraphicRaycaster>())
                Binder.Canvas_Canvas.gameObject.AddComponent<GraphicRaycaster>();

            if (Binder != null && Binder.ChoiceTemplate_Button != null)
                Binder.ChoiceTemplate_Button.gameObject.SetActive(false);
        }

        public override void OnShow(BasePanelArg arg = null)
        {
            base.OnShow(arg);
            DialogueManager.AttachPanel(this);
        }

        internal void Begin()
        {
            EnsureBinderReady();
            Binder.Canvas_Canvas.sortingOrder = short.MaxValue - 1;
            Binder.Canvas_Canvas.enabled = true;
            Binder.DialogueRoot_RectTransform.gameObject.SetActive(true);
        }

        internal void ShowNode(string speaker, Sprite portrait, string line,
            IReadOnlyList<string> choices, Action<int> onSelect)
        {
            EnsureBinderReady();
            var binder = Binder;
            binder.Portrait_Image.sprite = portrait;
            binder.Portrait_Image.gameObject.SetActive(portrait != null);
            binder.Speaker_Text.text = speaker ?? string.Empty;
            binder.Line_Text.text = line ?? string.Empty;

            float left = portrait ? 140f : 24f;
            Stretch(binder.Speaker_Text.rectTransform, new Vector2(0, .79f), Vector2.one, new Vector2(left, 0), new Vector2(-24, -12));
            Stretch(binder.Line_Text.rectTransform, new Vector2(0, .24f), new Vector2(1, .79f), new Vector2(left, 0), new Vector2(-24, 0));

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
            if (Binder != null && Binder.DialogueRoot_RectTransform != null)
                Binder.DialogueRoot_RectTransform.gameObject.SetActive(false);
            if (Binder != null && Binder.Canvas_Canvas)
                Binder.Canvas_Canvas.enabled = false;
        }

        public override void OnClose()
        {
            End();
            DialogueManager.DetachPanel(this);
            base.OnClose();
        }

        private void OnDestroy()
        {
            End();
            DialogueManager.DetachPanel(this);
        }

        private void EnsureBinderReady()
        {
            if (Binder == null || Binder.Canvas_Canvas == null || Binder.DialogueRoot_RectTransform == null || Binder.ChoiceTemplate_Button == null)
                throw new InvalidOperationException("[Dialogue] DialoguePanel 缺少 DialoguePanelBinder 或预制体节点引用，请检查 DialoguePanel.prefab。");
        }

        private void ClearChoices()
        {
            var choices = Binder != null ? Binder.Choices_RectTransform : null;
            if (!choices) return;
            var templateTransform = Binder.ChoiceTemplate_Button ? Binder.ChoiceTemplate_Button.transform : null;
            for (int i = choices.childCount - 1; i >= 0; i--)
            {
                var child = choices.GetChild(i);
                if (child == templateTransform) continue;
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
        }

        private void AddChoice(string label, int index, Action<int> onSelect, bool fullWidth)
        {
            var binder = Binder;
            var button = Instantiate(binder.ChoiceTemplate_Button, binder.Choices_RectTransform, false);
            button.name = index < 0 ? "Continue" : $"Choice {index}";
            button.gameObject.SetActive(true);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => onSelect?.Invoke(index));

            var text = button.GetComponentInChildren<Text>(true);
            if (text) text.text = label;

            var item = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
            item.preferredWidth = fullWidth ? Mathf.Max(180f, binder.DialogueRoot_RectTransform.rect.width * .78f) : 132f;
            item.preferredHeight = 40f;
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
