using System;
using UnityEngine;
using UnityEngine.UI;

namespace Yuki.Guide
{
    public sealed class PnlTutorial : BasePanel
    {
        [SerializeField] private Font font;

        private Canvas _canvas;
        internal GuideView View { get; private set; }

        public override void Init(Camera uiCamera)
        {
            base.Init(uiCamera);
            _canvas = transform.Find("Canvas").GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = _canvas.GetComponent<CanvasScaler>();
            if (!scaler) scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;
            _canvas.gameObject.AddComponent<GuideRaycaster>();
        }

        internal void Begin(GuideMode mode, Action skip)
        {
            _canvas.sortingOrder = short.MaxValue;
            View = new GuideView(_canvas, mode, font, skip);
            Canvas.ForceUpdateCanvases();
            View.Refresh(false);
        }

        public override void OnClose()
        {
            View?.Dispose();
            View = null;
        }
    }
}
