using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Yuki.Guide
{
    internal sealed class GuideView : IDisposable
    {
        private const string RectMaskShaderName = "UI/BeginnerGuidance/Rect";
        private static readonly int CenterId = Shader.PropertyToID("_Center");
        private static readonly int SliderXId = Shader.PropertyToID("_SliderX");
        private static readonly int SliderYId = Shader.PropertyToID("_SliderY");

        private static readonly Color Shade = new(0f, 0f, 0f, .65f);

        private readonly RectTransform _root;
        private readonly Image _mask;
        private readonly Material _maskMaterial;
        private readonly Image[] _shade;
        private readonly Image[] _border = new Image[4];
        private readonly Vector3[] _corners = new Vector3[4];
        private readonly GuideRaycaster _raycaster;
        private readonly Image _holeGuard;
        private readonly Text _hint;
        private readonly Image _tipBoxImage;
        private readonly RectTransform _tipBox;
        private readonly Image _tipPortrait;
        private readonly Text _tipSpeaker;
        private readonly Text _tipBody;
        private readonly Button _tipContinue;
        private readonly Button _skip;
        private readonly bool _forced;
        private readonly float _shrinkTime;

        private object _owner;
        private Button _target;
        private Action _onTipContinue;
        private Button _animatedTarget;
        private bool _hasAnimatedHole;
        private float _currentOffsetX;
        private float _currentOffsetY;
        private float _shrinkVelocityX;
        private float _shrinkVelocityY;

        public GuideView(Canvas canvas, TutorialPanelBinder binder, GuideMode mode, Shader maskShader, float shrinkTime)
        {
            if (binder == null || binder.GuideOverlay_RectTransform == null)
                throw new InvalidOperationException("[Guide] TutorialPanel 缺少 TutorialPanelBinder 或预制体节点引用，请检查 TutorialPanel.prefab。");

            _forced = mode == GuideMode.Forced;
            _shrinkTime = Mathf.Max(0f, shrinkTime);

            _root = binder.GuideOverlay_RectTransform;
            _root.gameObject.SetActive(true);

            _mask = binder.InputMask_Image;
            _holeGuard = binder.HoleGuard_Image;
            _border[0] = binder.FocusBorderLeft_Image;
            _border[1] = binder.FocusBorderRight_Image;
            _border[2] = binder.FocusBorderBottom_Image;
            _border[3] = binder.FocusBorderTop_Image;
            _hint = binder.Hint_Text;
            _tipBoxImage = binder.TipBox_Image;
            _tipBox = _tipBoxImage.rectTransform;
            _tipPortrait = binder.TipPortrait_Image;
            _tipSpeaker = binder.TipSpeaker_Text;
            _tipBody = binder.TipBody_Text;
            _tipContinue = binder.ContinueBtn_Button;
            _skip = binder.SkipBtn_Button;

            var shader = _forced ? (maskShader ? maskShader : Shader.Find(RectMaskShaderName)) : null;
            if (shader)
            {
                _mask.color = Shade;
                _mask.raycastTarget = true;
                _mask.enabled = true;
                _maskMaterial = new Material(shader);
                _mask.material = _maskMaterial;
                _maskMaterial.SetVector(CenterId, Vector4.zero);
                _maskMaterial.SetFloat(SliderXId, 0f);
                _maskMaterial.SetFloat(SliderYId, 0f);
            }
            else
            {
                _mask.enabled = false;
                _mask.material = null;
                _shade = new Image[4];
                int insertIndex = _mask.transform.GetSiblingIndex();
                for (int i = 0; i < 4; i++)
                {
                    _shade[i] = ImageUnder(_root, "Fallback Shade", Shade, _forced);
                    _shade[i].transform.SetSiblingIndex(insertIndex + i);
                }
            }

            _holeGuard.raycastTarget = _forced;
            _holeGuard.enabled = false;
            _raycaster = canvas.GetComponent<GuideRaycaster>();
            if (_raycaster) _raycaster.Hole = _holeGuard.gameObject;

            for (int i = 0; i < 4; i++)
                if (_border[i]) _border[i].enabled = false;

            _hint.text = string.Empty;
            _tipBoxImage.raycastTarget = _forced;
            _tipBox.gameObject.SetActive(false);
            _skip.gameObject.SetActive(false);
        }

        internal void TriggerTipContinue() => _onTipContinue?.Invoke();

        public void ShowClick(object owner, Button target, string hint)
        {
            _owner = owner;
            _target = target;
            _onTipContinue = null;
            _tipBox.gameObject.SetActive(false);
            _hint.text = hint;
        }

        public void ShowTip(object owner, string speaker, Sprite portrait, string body, Action onContinue)
        {
            _owner = owner;
            _target = null;
            _hint.text = string.Empty;
            _onTipContinue = onContinue;
            _tipBox.gameObject.SetActive(true);
            _tipPortrait.sprite = portrait;
            _tipPortrait.gameObject.SetActive(portrait != null);
            _tipSpeaker.text = speaker ?? string.Empty;
            _tipBody.text = body ?? string.Empty;
            float left = portrait ? 140f : 24f;
            Stretch(_tipSpeaker.rectTransform, new Vector2(0, .74f), Vector2.one, new Vector2(left, 0), new Vector2(-24, -12));
            Stretch(_tipBody.rectTransform, new Vector2(0, .28f), new Vector2(1, .74f), new Vector2(left, 0), new Vector2(-24, 0));
            _tipContinue.gameObject.SetActive(onContinue != null);
        }

        public void Clear(object owner)
        {
            if (_owner != owner) return;
            _owner = null;
            _target = null;
            _onTipContinue = null;
            _hint.text = string.Empty;
            _tipBox.gameObject.SetActive(false);
        }

        public void Refresh(bool canSkip)
        {
            Rect screen = _root.rect;
            bool hasTarget = TryGetTargetBounds(screen, out Rect hole);
            if (_raycaster) _raycaster.Target = hasTarget && _forced ? _target.gameObject : null;
            _holeGuard.enabled = _raycaster && _raycaster.Target != null;
            if (hasTarget) SetBounds(_holeGuard.rectTransform, hole);
            _skip.gameObject.SetActive(_forced && canSkip);

            Rect visualHole = UpdateShrinkBounds(screen, hasTarget, hole);
            ApplyMask(screen, hasTarget, hole, visualHole);
            UpdateHintPlacement(screen, hasTarget, hole);

            for (int i = 0; i < 4; i++) _border[i].enabled = hasTarget;
            if (!hasTarget) return;
            const float width = 3f;
            SetBounds(_border[0].rectTransform, Rect.MinMaxRect(visualHole.xMin - width, visualHole.yMin, visualHole.xMin, visualHole.yMax));
            SetBounds(_border[1].rectTransform, Rect.MinMaxRect(visualHole.xMax, visualHole.yMin, visualHole.xMax + width, visualHole.yMax));
            SetBounds(_border[2].rectTransform, Rect.MinMaxRect(visualHole.xMin - width, visualHole.yMin - width, visualHole.xMax + width, visualHole.yMin));
            SetBounds(_border[3].rectTransform, Rect.MinMaxRect(visualHole.xMin - width, visualHole.yMax, visualHole.xMax + width, visualHole.yMax + width));
        }

        private Rect UpdateShrinkBounds(Rect screen, bool hasTarget, Rect hole)
        {
            if (!hasTarget)
            {
                _animatedTarget = null;
                _hasAnimatedHole = false;
                _currentOffsetX = 0f;
                _currentOffsetY = 0f;
                _shrinkVelocityX = 0f;
                _shrinkVelocityY = 0f;
                return default;
            }

            float targetX = hole.width * 0.5f;
            float targetY = hole.height * 0.5f;
            if (!_hasAnimatedHole || _animatedTarget != _target)
            {
                _animatedTarget = _target;
                _hasAnimatedHole = true;
                _shrinkVelocityX = 0f;
                _shrinkVelocityY = 0f;
                if (_forced && _shrinkTime > 0f && screen.width > 0f && screen.height > 0f)
                {
                    _currentOffsetX = Mathf.Max(
                        Mathf.Abs(screen.xMin - hole.center.x),
                        Mathf.Abs(screen.xMax - hole.center.x));
                    _currentOffsetY = Mathf.Max(
                        Mathf.Abs(screen.yMin - hole.center.y),
                        Mathf.Abs(screen.yMax - hole.center.y));
                }
                else
                {
                    _currentOffsetX = targetX;
                    _currentOffsetY = targetY;
                }
            }
            else if (_forced && _shrinkTime > 0f)
            {
                float dt = Time.unscaledDeltaTime;
                if (dt > 0f)
                {
                    _currentOffsetX = Mathf.SmoothDamp(_currentOffsetX, targetX, ref _shrinkVelocityX, _shrinkTime, Mathf.Infinity, dt);
                    _currentOffsetY = Mathf.SmoothDamp(_currentOffsetY, targetY, ref _shrinkVelocityY, _shrinkTime, Mathf.Infinity, dt);
                    if (Mathf.Abs(_currentOffsetX - targetX) < 0.5f) _currentOffsetX = targetX;
                    if (Mathf.Abs(_currentOffsetY - targetY) < 0.5f) _currentOffsetY = targetY;
                }
            }
            else
            {
                _currentOffsetX = targetX;
                _currentOffsetY = targetY;
            }

            return Rect.MinMaxRect(
                Mathf.Max(screen.xMin, hole.center.x - _currentOffsetX),
                Mathf.Max(screen.yMin, hole.center.y - _currentOffsetY),
                Mathf.Min(screen.xMax, hole.center.x + _currentOffsetX),
                Mathf.Min(screen.yMax, hole.center.y + _currentOffsetY));
        }

        private void ApplyMask(Rect screen, bool hasTarget, Rect hole, Rect visualHole)
        {
            if (_mask && _maskMaterial)
            {
                _mask.enabled = _forced;
                if (_forced)
                {
                    if (hasTarget)
                    {
                        _maskMaterial.SetVector(CenterId, new Vector4(hole.center.x, hole.center.y, 0f, 0f));
                        _maskMaterial.SetFloat(SliderXId, _currentOffsetX);
                        _maskMaterial.SetFloat(SliderYId, _currentOffsetY);
                    }
                    else
                    {
                        _maskMaterial.SetVector(CenterId, Vector4.zero);
                        _maskMaterial.SetFloat(SliderXId, 0f);
                        _maskMaterial.SetFloat(SliderYId, 0f);
                    }
                }
                return;
            }

            if (_shade == null) return;
            if (_forced)
            {
                if (hasTarget)
                {
                    SetBounds(_shade[0].rectTransform, Rect.MinMaxRect(screen.xMin, screen.yMin, visualHole.xMin, screen.yMax));
                    SetBounds(_shade[1].rectTransform, Rect.MinMaxRect(visualHole.xMax, screen.yMin, screen.xMax, screen.yMax));
                    SetBounds(_shade[2].rectTransform, Rect.MinMaxRect(visualHole.xMin, screen.yMin, visualHole.xMax, visualHole.yMin));
                    SetBounds(_shade[3].rectTransform, Rect.MinMaxRect(visualHole.xMin, visualHole.yMax, visualHole.xMax, screen.yMax));
                }
                else SetBounds(_shade[0].rectTransform, screen);
            }
            for (int i = 0; i < 4; i++) _shade[i].enabled = _forced && (hasTarget || i == 0);
        }

        private void UpdateHintPlacement(Rect screen, bool hasTarget, Rect hole)
        {
            if (!_hint) return;
            bool placeAtBottom = hasTarget && hole.yMax > screen.yMax - 120f;
            if (placeAtBottom)
                Stretch(_hint.rectTransform, new Vector2(.08f, 0f), new Vector2(.92f, 0f),
                    new Vector2(0, 54), new Vector2(0, 100));
            else
                Stretch(_hint.rectTransform, new Vector2(.08f, 1f), new Vector2(.92f, 1f),
                    new Vector2(0, -100), new Vector2(0, -54));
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
            _owner = null;
            _target = null;
            _onTipContinue = null;

            if (_raycaster)
            {
                _raycaster.Hole = null;
                _raycaster.Target = null;
            }
            if (_mask)
            {
                _mask.material = null;
                _mask.enabled = false;
            }
            if (_maskMaterial) DestroyObject(_maskMaterial);
            if (_shade != null)
            {
                foreach (var img in _shade)
                    if (img) DestroyObject(img.gameObject);
            }
            if (_holeGuard) _holeGuard.enabled = false;
            for (int i = 0; i < 4; i++)
                if (_border[i]) _border[i].enabled = false;
            if (_hint) _hint.text = string.Empty;
            if (_tipBox) _tipBox.gameObject.SetActive(false);
            if (_skip) _skip.gameObject.SetActive(false);
            if (_root) _root.gameObject.SetActive(false);
        }

        private static Image ImageUnder(Transform parent, string name, Color color, bool raycast = false)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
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

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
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
