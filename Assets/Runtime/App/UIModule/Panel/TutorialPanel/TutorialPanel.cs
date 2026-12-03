using System;
using UnityEngine;
using UnityEngine.UI;

namespace Yuki.Guide
{
    public sealed partial class TutorialPanel : BasePanel<TutorialPanelBinder>
    {
        [SerializeField] private Shader maskShader;
        [SerializeField, Min(0f)] private float shrinkTime = 0.5f;

        private Action _onSkip;

        internal GuideView View { get; private set; }

        public override void Init(Camera uiCamera)
        {
            base.Init(uiCamera);
            var canvas = Binder.Canvas_Canvas;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            canvas.enabled = false;

            var scaler = canvas.GetComponent<CanvasScaler>();
            if (!scaler) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;

            foreach (var raycaster in canvas.GetComponents<GraphicRaycaster>())
                if (raycaster is not GuideRaycaster) raycaster.enabled = false;
            if (!canvas.GetComponent<GuideRaycaster>())
                canvas.gameObject.AddComponent<GuideRaycaster>();

            if (Binder.GuideOverlay_RectTransform != null)
                Binder.GuideOverlay_RectTransform.gameObject.SetActive(false);
        }

        public override void OnShow(BasePanelArg arg = null)
        {
            base.OnShow(arg);
            TutorialManager.AttachPanel(this);
        }

        internal void Begin(GuideMode mode, Action skip)
        {
            View?.Dispose();
            _onSkip = skip;
            var canvas = Binder.Canvas_Canvas;
            canvas.sortingOrder = short.MaxValue;
            canvas.enabled = true;
            View = new GuideView(canvas, Binder, mode, maskShader, shrinkTime);
            Canvas.ForceUpdateCanvases();
            View.Refresh(false);
        }

        internal void SetOverlayVisible(bool visible)
        {
            if (Binder != null && Binder.Canvas_Canvas)
                Binder.Canvas_Canvas.enabled = visible && View != null;
        }

        internal void End()
        {
            _onSkip = null;
            View?.Dispose();
            View = null;
            if (Binder != null && Binder.Canvas_Canvas)
                Binder.Canvas_Canvas.enabled = false;
        }

        public override void OnClose()
        {
            End();
            TutorialManager.DetachPanel(this);
            base.OnClose();
        }

        private void OnDestroy()
        {
            End();
            TutorialManager.DetachPanel(this);
        }
    }
}
