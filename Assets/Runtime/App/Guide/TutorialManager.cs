using System;
using System.Collections.Generic;
using System.Threading;
using BehaviorDesigner.Runtime.Tasks;
using Cysharp.Threading.Tasks;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using BDTree = BehaviorDesigner.Runtime.BehaviorTree;

namespace Yuki.Guide
{
    [AddComponentMenu("Yuki/Tutorial Manager")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-500)]
    public sealed class TutorialManager : MonoBehaviour
    {
        private sealed class Run
        {
            public GuideContext Context;
            public CancellationToken Cancellation;
            public readonly UniTaskCompletionSource<GuideResult> Completion = new();
            public readonly HashSet<string> WatchedConditions = new();
            public readonly Dictionary<GuideBeforeCheck, bool> BeforeChecks = new();
            public GuideResult? Result;
            public AsyncOperationHandle<GuideDefinition> Asset;
            public GuideDefinition Definition;
            public BDTree Tree;
            public TutorialPanel Panel;
            public string Address;
            public bool Started;
            public bool Finishing;
            public bool RequeueOnConditionLost;
            public int SceneHandle;
            public EventSystem EventSystem;
            public GameObject PreviousSelection;
            public bool NavigationWasEnabled;
            public int StartFrame;
            public float LastProgress;
        }

        private sealed class QueuedItem
        {
            public string Key;
            public string Address;
            public GuideDefinition Definition;
            public AsyncOperationHandle<GuideDefinition> Asset;
            public GuideContext Context;
            public bool RequeueOnConditionLost;
        }

        [SerializeField, Min(0f), LabelText("卡住可跳过时长 (秒)")]
        private float skipAfterSeconds = 15f;

#if UNITY_EDITOR
        [ShowInInspector, LabelText("配置教程"), InlineEditor(InlineEditorObjectFieldModes.Boxed)]
        private GuideDefinition _editingTutorial;
#endif

        private readonly List<QueuedItem> _queue = new();
        private readonly HashSet<string> _completed = new(StringComparer.Ordinal);
        private TutorialPanel _panel;
        private Run _run;

        public static TutorialManager Instance { get; private set; }

        public event Action<string> OnTutorialStarted;
        public event Action<string, GuideResult> OnTutorialFinished;

        public float SkipAfterSeconds => skipAfterSeconds;
        public bool IsRunning => _run != null;

        [ShowInInspector, ReadOnly, LabelText("引导面板就绪")]
        public bool IsReady => _panel && _panel.isActiveAndEnabled;

        [ShowInInspector, ReadOnly, LabelText("当前教程")]
        public GuideDefinition CurrentTutorial => _run?.Definition;

        public string CurrentTutorialAddress => _run?.Address;
        public string CurrentTutorialKey => _run?.Definition ? _run.Definition.TutorialKey : _run?.Address;
        public int QueuedCount => _queue.Count;

        [ShowInInspector, ReadOnly, LabelText("等待队列")]
        public IReadOnlyList<string> QueuedLabels => GetQueuedLabels();

        [ShowInInspector, ReadOnly, LabelText("已完成数")]
        public int CompletedCount => _completed.Count;
        public bool BlocksGameplayInput => _run?.Tree && _run.Definition.Mode == GuideMode.Forced && _run.Result == null;
        public bool CanSkip => _run?.Tree && _run.Definition.Mode == GuideMode.Forced && _run.Result == null &&
                               Time.unscaledTime - _run.LastProgress >= skipAfterSeconds;

        internal bool IsWeak => _run?.Definition?.Mode == GuideMode.Weak;
        internal GuideContext Context => _run?.Context;
        internal bool IsStopping => _run == null || _run.Result.HasValue;

        public IReadOnlyList<string> GetQueuedLabels()
        {
            var labels = new string[_queue.Count];
            for (int i = 0; i < _queue.Count; i++)
                labels[i] = _queue[i].Definition ? _queue[i].Definition.TutorialKey : _queue[i].Address;
            return labels;
        }

        internal static void AttachPanel(TutorialPanel panel)
        {
            if (!panel) return;
            if (!Instance) new GameObject(nameof(TutorialManager)).AddComponent<TutorialManager>();
            Instance._panel = panel;
        }

        internal static void DetachPanel(TutorialPanel panel)
        {
            if (!Instance || Instance._panel != panel) return;
            Instance.Cancel();
            Instance.Finish();
            Instance._panel = null;
        }

        private void Awake()
        {
            if (Instance && Instance != this)
            {
                if (GetComponents<Component>().Length <= 2) DestroyObject(gameObject);
                else DestroyObject(this);
                return;
            }
            Instance = this;
            if (transform.parent)
            {
                Debug.LogWarning("[Guide] TutorialManager 应挂在根对象上，已自动解除父级以启用 DontDestroyOnLoad。", this);
                transform.SetParent(null, true);
            }
            if (Application.isPlaying) DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            Cancel();
            Finish();
            ClearQueue();
            if (Instance == this) Instance = null;
        }

        #region Completion State

        public bool IsCompleted(string key) => !string.IsNullOrEmpty(key) && _completed.Contains(key);

        public void MarkCompleted(string key)
        {
            if (!string.IsNullOrEmpty(key)) _completed.Add(key);
        }

        public void SetCompleted(string key, bool completed)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (completed) _completed.Add(key);
            else _completed.Remove(key);
        }

        public void LoadCompleted(IEnumerable<string> keys)
        {
            _completed.Clear();
            if (keys == null) return;
            foreach (string key in keys)
                if (!string.IsNullOrEmpty(key)) _completed.Add(key);
        }

        public void ClearCompleted() => _completed.Clear();

        public bool IsTutorialRunning(string key) =>
            !string.IsNullOrEmpty(key) && _run != null &&
            (string.Equals(CurrentTutorialKey, key, StringComparison.Ordinal) ||
             string.Equals(_run.Address, key, StringComparison.Ordinal));

        public bool IsTutorialRunningOrCompleted(string key) => IsTutorialRunning(key) || IsCompleted(key);

        #endregion

        #region Queue

        public bool Enqueue(GuideDefinition definition, GuideContext context, bool forceFront = false, bool requeueOnConditionLost = false)
        {
            if (!definition) return false;
            if (context == null) throw new ArgumentNullException(nameof(context));
            string key = definition.TutorialKey;
            if (IsTutorialRunningOrCompleted(key) || IsQueued(key)) return false;

            var item = new QueuedItem
            {
                Key = key,
                Definition = definition,
                Context = context,
                RequeueOnConditionLost = requeueOnConditionLost
            };
            if (forceFront) _queue.Insert(0, item);
            else _queue.Add(item);
            return true;
        }

        public bool Enqueue(string address, GuideContext context, bool forceFront = false, bool requeueOnConditionLost = false)
        {
            if (string.IsNullOrWhiteSpace(address)) return false;
            if (context == null) throw new ArgumentNullException(nameof(context));
            string key = ExtractKey(address);
            if (IsTutorialRunningOrCompleted(key) || IsTutorialRunningOrCompleted(address) || IsQueued(key) || IsQueued(address))
                return false;

            var item = new QueuedItem
            {
                Key = key,
                Address = address,
                Asset = Addressables.LoadAssetAsync<GuideDefinition>(address),
                Context = context,
                RequeueOnConditionLost = requeueOnConditionLost
            };
            if (forceFront) _queue.Insert(0, item);
            else _queue.Add(item);
            return true;
        }

        public bool IsQueued(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < _queue.Count; i++)
            {
                var item = _queue[i];
                if (string.Equals(item.Key, key, StringComparison.Ordinal) ||
                    string.Equals(item.Address, key, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public bool RemoveQueued(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < _queue.Count; i++)
            {
                var item = _queue[i];
                if (!string.Equals(item.Key, key, StringComparison.Ordinal) &&
                    !string.Equals(item.Address, key, StringComparison.Ordinal))
                    continue;
                ReleaseQueuedItem(item);
                _queue.RemoveAt(i);
                return true;
            }
            return false;
        }

        public void ClearQueue()
        {
            for (int i = 0; i < _queue.Count; i++)
                ReleaseQueuedItem(_queue[i]);
            _queue.Clear();
        }

        private void TryStartNextQueued()
        {
            if (_run != null || !IsReady || _queue.Count == 0) return;

            for (int i = 0; i < _queue.Count; i++)
            {
                var item = _queue[i];
                if (!item.Definition)
                {
                    if (!item.Asset.IsValid() || !item.Asset.IsDone) continue;
                    if (item.Asset.Status != AsyncOperationStatus.Succeeded || !item.Asset.Result)
                    {
                        Debug.LogError($"[Guide] 队列引导加载失败：{item.Address}", this);
                        ReleaseQueuedItem(item);
                        _queue.RemoveAt(i--);
                        continue;
                    }
                    item.Definition = item.Asset.Result;
                    item.Key = item.Definition.TutorialKey;
                    if (IsCompleted(item.Key))
                    {
                        ReleaseQueuedItem(item);
                        _queue.RemoveAt(i--);
                        continue;
                    }
                }

                if (!item.Definition.CanExecute(item.Context)) continue;

                _queue.RemoveAt(i);
                var handle = item.Asset;
                item.Asset = default;
                Play(item.Context, default, run =>
                {
                    run.Address = item.Address;
                    run.Asset = handle;
                    run.RequeueOnConditionLost = item.RequeueOnConditionLost;
                    Prepare(run, item.Definition);
                }).Forget();
                return;
            }
        }

        private static void ReleaseQueuedItem(QueuedItem item)
        {
            if (item.Asset.IsValid()) Addressables.Release(item.Asset);
            item.Asset = default;
        }

        private static string ExtractKey(string address)
        {
            int slash = address.LastIndexOf('/');
            return slash >= 0 && slash + 1 < address.Length ? address.Substring(slash + 1) : address;
        }

        #endregion

        public UniTask<GuideResult> PlayAsync(string address, GuideContext context, CancellationToken cancellation = default)
        {
            return Play(context, cancellation, run =>
            {
                run.Address = address;
                run.Asset = Addressables.LoadAssetAsync<GuideDefinition>(address);
                // Update polls the handle so all exits release it through the same path.
            });
        }

        public UniTask<GuideResult> PlayAsync(GuideDefinition definition, GuideContext context, CancellationToken cancellation = default)
        {
            return Play(context, cancellation, run => Prepare(run, definition));
        }

        public bool TrySkip()
        {
            if (!CanSkip) return false;
            RequestStop(GuideResult.Skipped);
            return true;
        }

        public void Cancel() => RequestStop(GuideResult.Cancelled);

        public void NotifyPlayerAction()
        {
            if (IsWeak) RequestStop(GuideResult.PlayerInterrupted);
        }

        private UniTask<GuideResult> Play(GuideContext context, CancellationToken cancellation, System.Action<Run> start)
        {
            if (_run != null) return UniTask.FromResult(GuideResult.Busy);
            if (Instance != this || !isActiveAndEnabled || cancellation.IsCancellationRequested)
                return UniTask.FromResult(GuideResult.Cancelled);
            if (!_panel || !_panel.isActiveAndEnabled)
            {
                Debug.LogWarning("[Guide] 引导面板 TutorialPanel 尚未就绪，请先通过 UI 模块打开 TutorialPanel。", this);
                return UniTask.FromResult(GuideResult.Cancelled);
            }

            var run = new Run
            {
                Context = context ?? throw new ArgumentNullException(nameof(context)),
                Cancellation = cancellation,
                Panel = _panel,
                SceneHandle = SceneManager.GetActiveScene().handle
            };
            _run = run;
            try { start(run); }
            catch (Exception error) { Fail(error); }
            if (run.Result.HasValue) Finish();
            return run.Completion.Task;
        }

        private void Prepare(Run run, GuideDefinition definition)
        {
            if (!definition || !definition.Tree) throw new InvalidOperationException("引导缺少 Behavior Designer 外部树。");
            run.Definition = definition;
            if (!CheckConditions(run, definition.BeforeConditions, GuideResult.PreconditionFailed) || run.Result.HasValue)
                return;
            if (!CheckConditions(run, definition.RuntimeConditions, GuideResult.ConditionLost) || run.Result.HasValue)
                return;
            if (IsCancelled(run) || !run.Panel || !run.Panel.isActiveAndEnabled)
            {
                Cancel();
                return;
            }
            run.Panel.Begin(definition.Mode, () => TrySkip());
            StartTree(run);
            run.Started = true;
            OnTutorialStarted?.Invoke(definition.TutorialKey);
            if (BlocksGameplayInput) LockNavigation(run);
        }

        private void StartTree(Run run)
        {
            run.StartFrame = Time.frameCount;
            run.LastProgress = Time.unscaledTime;

            var owner = new GameObject(run.Definition.name);
            owner.SetActive(false);
            owner.transform.SetParent(transform, false);
            var tree = owner.AddComponent<BDTree>();
            run.Tree = tree;
            tree.StartWhenEnabled = false;
            tree.ExternalBehavior = run.Definition.Tree;
            tree.OnBehaviorEnd += OnTreeEnded;
            owner.SetActive(true);
            tree.EnableBehavior();
            if (tree.ExecutionStatus != TaskStatus.Running && run.Result == null)
                throw new InvalidOperationException($"引导树无法运行：{run.Definition.name}");
        }

        private void Update()
        {
            var run = _run;
            if (run == null || run.Result.HasValue) return;
            try
            {
                if (IsCancelled(run))
                {
                    Cancel();
                    return;
                }
                if (!run.Definition)
                {
                    if (!run.Asset.IsValid() || !run.Asset.IsDone) return;
                    if (run.Asset.Status != AsyncOperationStatus.Succeeded)
                        throw new InvalidOperationException("无法加载引导资源。", run.Asset.OperationException);
                    Prepare(run, run.Asset.Result);
                    return;
                }
                if (!run.Tree) return;
                if (!run.Panel || !run.Panel.isActiveAndEnabled)
                {
                    Cancel();
                    return;
                }
                if (!CheckConditions(run, run.Definition.RuntimeConditions, GuideResult.ConditionLost) || run.Result.HasValue)
                    return;
                foreach (string key in run.WatchedConditions)
                {
                    if (run.Context.Check(key)) continue;
                    RequestStop(GuideResult.ConditionLost);
                    return;
                }
                if (IsWeak && Time.frameCount != run.StartFrame && HasPlayerInput())
                    NotifyPlayerAction();
                if (BlocksGameplayInput) LockNavigation(run);
            }
            catch (Exception error) { Fail(error); }
        }

        private void LateUpdate()
        {
            if (_run == null)
            {
                TryStartNextQueued();
                return;
            }
            if (_run.Result.HasValue)
            {
                Finish();
                TryStartNextQueued();
                return;
            }
            try
            {
                if (_run.Panel) _run.Panel.View?.Refresh(CanSkip);
            }
            catch (Exception error) { Fail(error); Finish(); }
        }

        private void OnDisable()
        {
            Cancel();
            Finish();
        }

        private static bool IsCancelled(Run run) =>
            run.Cancellation.IsCancellationRequested || SceneManager.GetActiveScene().handle != run.SceneHandle;

        private void OnTreeEnded(BehaviorDesigner.Runtime.Behavior behavior) =>
            RequestStop(behavior.ExecutionStatus == TaskStatus.Success ? GuideResult.Completed : GuideResult.Failed);

        internal void RequestStop(GuideResult result)
        {
            if (_run != null && !_run.Result.HasValue) _run.Result = result;
        }

        private bool CheckConditions(Run run, IReadOnlyList<ICondition> conditions, GuideResult failure)
        {
            if (conditions == null) return true;
            for (int i = 0; i < conditions.Count; i++)
            {
                var condition = conditions[i];
                if (condition == null)
                {
                    Debug.LogWarning($"[Guide] 教程 {run.Definition?.name} 存在空条件（索引 {i}），结果：{failure}。", this);
                    RequestStop(failure);
                    return false;
                }
                if (condition.CanRun(run.Context)) continue;
                Debug.Log($"[Guide] 教程 {run.Definition?.name} 条件未通过：{condition.Desc}，结果：{failure}。", this);
                RequestStop(failure);
                return false;
            }
            return true;
        }

        internal bool CheckBefore(GuideBeforeCheck task, string key)
        {
            if (_run.BeforeChecks.TryGetValue(task, out bool passed)) return passed;
            passed = _run.Context.Check(key);
            _run.BeforeChecks.Add(task, passed);
            if (!passed) RequestStop(GuideResult.PreconditionFailed);
            return passed;
        }

        internal bool WatchCondition(string key)
        {
            if (!_run.Context.Check(key))
            {
                RequestStop(GuideResult.ConditionLost);
                return false;
            }
            _run.WatchedConditions.Add(key);
            return true;
        }

        internal void Progress()
        {
            if (_run != null) _run.LastProgress = Time.unscaledTime;
        }

        internal GuideView GetView() => _run.Panel.View;

        internal void SetOverlayVisible(bool visible)
        {
            if (_run?.Panel) _run.Panel.SetOverlayVisible(visible);
        }

        internal void Fail(Exception error)
        {
            RequestStop(GuideResult.Failed);
            Debug.LogException(error, this);
        }

        private void Finish()
        {
            var run = _run;
            if (run?.Result == null || run.Finishing) return;
            run.Finishing = true;
            var result = run.Result.Value;
            string tutorialKey = run.Definition ? run.Definition.TutorialKey : run.Address;
            try
            {
                if (run.Tree)
                {
                    run.Tree.OnBehaviorEnd -= OnTreeEnded;
                    try { run.Tree.DisableBehavior(); }
                    finally { DestroyObject(run.Tree.gameObject); }
                }
            }
            catch (Exception error) { Debug.LogException(error, this); }
            finally
            {
                try
                {
                    if (run.Panel) run.Panel.End();
                }
                catch (Exception error) { Debug.LogException(error, this); }
                finally
                {
                    try
                    {
                        RestoreNavigation(run);
                        if (run.Asset.IsValid()) Addressables.Release(run.Asset);
                    }
                    finally
                    {
                        _run = null;
                        if (result == GuideResult.Completed && !string.IsNullOrEmpty(tutorialKey))
                            _completed.Add(tutorialKey);
                        if (run.RequeueOnConditionLost && result == GuideResult.ConditionLost)
                        {
                            if (!string.IsNullOrEmpty(run.Address))
                                Enqueue(run.Address, run.Context, forceFront: true, requeueOnConditionLost: true);
                            else if (run.Definition)
                                Enqueue(run.Definition, run.Context, forceFront: true, requeueOnConditionLost: true);
                        }
                        if (run.Started && !string.IsNullOrEmpty(tutorialKey))
                            OnTutorialFinished?.Invoke(tutorialKey, result);
                        run.Completion.TrySetResult(result);
                    }
                }
            }
        }

        private static void LockNavigation(Run run)
        {
            if (run.EventSystem == EventSystem.current) return;
            RestoreNavigation(run);
            var current = EventSystem.current;
            if (!current) return;
            run.EventSystem = current;
            run.NavigationWasEnabled = current.sendNavigationEvents;
            run.PreviousSelection = current.currentSelectedGameObject;
            current.sendNavigationEvents = false;
            if (!current.alreadySelecting) current.SetSelectedGameObject(null);
        }

        private static void RestoreNavigation(Run run)
        {
            if (run.EventSystem)
            {
                run.EventSystem.sendNavigationEvents = run.NavigationWasEnabled;
                if (run.PreviousSelection && run.PreviousSelection.activeInHierarchy &&
                    !run.EventSystem.currentSelectedGameObject && !run.EventSystem.alreadySelecting)
                    run.EventSystem.SetSelectedGameObject(run.PreviousSelection);
            }
            run.EventSystem = null;
            run.PreviousSelection = null;
        }

        private static bool HasPlayerInput()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (UnityEngine.Input.anyKeyDown || UnityEngine.Input.mouseScrollDelta.sqrMagnitude > 0f) return true;
            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                if (UnityEngine.Input.GetTouch(i).phase == UnityEngine.TouchPhase.Began) return true;
            }
#endif
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            if (Keyboard.current?.anyKey.wasPressedThisFrame == true || mouse?.leftButton.wasPressedThisFrame == true ||
                mouse?.rightButton.wasPressedThisFrame == true || mouse?.middleButton.wasPressedThisFrame == true ||
                mouse?.forwardButton.wasPressedThisFrame == true || mouse?.backButton.wasPressedThisFrame == true ||
                mouse?.scroll.ReadValue().sqrMagnitude > 0f) return true;
            if (Touchscreen.current != null)
                foreach (var touch in Touchscreen.current.touches)
                    if (touch.press.wasPressedThisFrame)
                        return true;
            foreach (var gamepad in Gamepad.all)
            {
                if (gamepad.leftStick.ReadValue().sqrMagnitude > .25f || gamepad.rightStick.ReadValue().sqrMagnitude > .25f)
                    return true;
                foreach (var control in gamepad.allControls)
                    if (control is UnityEngine.InputSystem.Controls.ButtonControl button && button.wasPressedThisFrame)
                        return true;
            }
#endif
            return false;
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
