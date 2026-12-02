using System;
using UnityEngine;
using UnityEngine.UI;

namespace Yuki.Guide
{
    public sealed class PnlTutorial : BasePanel
    {
        [SerializeField] private Font font;
        [SerializeField] private Shader maskShader;
        [SerializeField, Min(0f)] private float shrinkTime = 0.5f;

        private Canvas _canvas;
        internal GuideView View { get; private set; }

        public override void Init(Camera uiCamera)
        {
            base.Init(uiCamera);
            _canvas = transform.Find("Canvas").GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = short.MaxValue;
            _canvas.enabled = false;

            var scaler = _canvas.GetComponent<CanvasScaler>();
            if (!scaler) scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;

            foreach (var raycaster in _canvas.GetComponents<GraphicRaycaster>())
                if (raycaster is not GuideRaycaster) raycaster.enabled = false;
            if (!_canvas.GetComponent<GuideRaycaster>())
                _canvas.gameObject.AddComponent<GuideRaycaster>();
        }

        public override void OnShow(BasePanelArg arg = null)
        {
            TutorialManager.AttachPanel(this);
        }

        internal void Begin(GuideMode mode, Action skip)
        {
            View?.Dispose();
            _canvas.sortingOrder = short.MaxValue;
            _canvas.enabled = true;
            View = new GuideView(_canvas, mode, font, maskShader, shrinkTime, skip);
            Canvas.ForceUpdateCanvases();
            View.Refresh(false);
        }

        internal void SetOverlayVisible(bool visible)
        {
            if (_canvas) _canvas.enabled = visible && View != null;
        }

        internal void End()
        {
            View?.Dispose();
            View = null;
            if (_canvas) _canvas.enabled = false;
        }

        public override void OnClose()
        {
            End();
            TutorialManager.DetachPanel(this);
        }

        private void OnDestroy()
        {
            End();
            TutorialManager.DetachPanel(this);
        }
    }
}
