using System;
using System.Collections.Generic;
using System.Threading;
using BehaviorDesigner.Runtime.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using BDTree = BehaviorDesigner.Runtime.BehaviorTree;

namespace Yuki.Guide
{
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
            public IUIManager UIManager;
            public GuideResult? Result;
            public AsyncOperationHandle<GuideDefinition> Asset;
            public GuideDefinition Definition;
            public BDTree Tree;
            public PnlTutorial Panel;
            public string InitialAddress;
            public bool OpeningPanel;
            public bool Finishing;
            public int SceneHandle;
            public EventSystem EventSystem;
            public GameObject PreviousSelection;
            public bool NavigationWasEnabled;
            public int StartFrame;
            public float LastProgress;
        }

        private IUIManager _uiManager;
        private Run _run;

        public static TutorialManager Instance { get; private set; }
        public bool IsRunning => _run != null;
        public GuideDefinition CurrentTutorial => _run?.Definition;
        public string CurrentAddress => _run?.InitialAddress;
        public string LastTutorial { get; private set; }
        public GuideResult? LastResult { get; private set; }
        public string LastFailedCondition { get; private set; }
        public bool BlocksGameplayInput => _run?.Tree && _run.Definition.Mode == GuideMode.Forced && _run.Result == null;
        public bool CanSkip => _run?.Tree && _run.Result == null &&
                               Time.unscaledTime - _run.LastProgress >= _run.Definition.SkipAfterSeconds;

        public string CurrentStep
        {
            get
            {
                if (_run == null) return "空闲";
                if (!_run.Definition) return "加载教程";
                if (_run.OpeningPanel) return "加载引导面板";
                if (_run.Tree)
                {
                    var tasks = _run.Tree.GetActiveTasks();
                    if (tasks?.Count > 0) return tasks[tasks.Count - 1].FriendlyName;
                }
                return "准备步骤";
            }
        }

        internal bool IsWeak => _run?.Definition?.Mode == GuideMode.Weak;
        internal GuideContext Context => _run?.Context;
        internal bool IsStopping => _run == null || _run.Result.HasValue;

        public static TutorialManager Initialize(IUIManager uiManager)
        {
            if (uiManager == null) throw new ArgumentNullException(nameof(uiManager));
            if (!Instance) new GameObject(nameof(TutorialManager)).AddComponent<TutorialManager>();
            Instance._uiManager = uiManager;
            return Instance;
        }

        private void Awake()
        {
            if (Instance && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public UniTask<GuideResult> PlayAsync(string address, GuideContext context, CancellationToken cancellation = default)
        {
            return Play(context, cancellation, run =>
            {
                run.InitialAddress = address;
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
            if (Instance != this || _uiManager == null || !isActiveAndEnabled || cancellation.IsCancellationRequested)
                return UniTask.FromResult(GuideResult.Cancelled);

            var run = new Run
            {
                Context = context ?? throw new ArgumentNullException(nameof(context)),
                Cancellation = cancellation,
                UIManager = _uiManager,
                SceneHandle = SceneManager.GetActiveScene().handle
            };
            _run = run;
            LastFailedCondition = null;
            try { start(run); }
            catch (Exception error) { Fail(error); }
            return run.Completion.Task;
        }

        private void Prepare(Run run, GuideDefinition definition)
        {
            if (!definition || !definition.Tree) throw new InvalidOperationException("引导缺少 Behavior Designer 外部树。");
            run.Definition = definition;
            if (CheckConditions(run, definition.BeforeConditions, GuideResult.PreconditionFailed) && !run.Result.HasValue)
                OpenPanelAndStartAsync(run).Forget();
        }

        private async UniTask OpenPanelAndStartAsync(Run run)
        {
            run.OpeningPanel = true;
            try
            {
                run.Panel = await run.UIManager.OpenPanelAsync<PnlTutorial>();
                if (run.Result.HasValue) return;
                if (IsCancelled(run))
                {
                    Cancel();
                    return;
                }
                if (!CheckConditions(run, run.Definition.RuntimeConditions, GuideResult.ConditionLost) || run.Result.HasValue)
                    return;
                run.Panel.Begin(run.Definition.Mode, () => TrySkip());
                StartTree(run);
                if (BlocksGameplayInput) LockNavigation(run);
            }
            catch (Exception error) { Fail(error); }
            finally
            {
                run.OpeningPanel = false;
                if (run.Result.HasValue) Finish();
            }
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
            if (_run == null) return;
            if (_run.Result.HasValue)
            {
                Finish();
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

        private bool CheckConditions(Run run, IReadOnlyList<TutorialCondition> conditions, GuideResult failure)
        {
            foreach (var condition in conditions)
            {
                if (condition && condition.Evaluate(run.Context)) continue;
                LastFailedCondition = condition ? condition.name : "条件资源缺失";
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

        internal void Fail(Exception error)
        {
            RequestStop(GuideResult.Failed);
            Debug.LogException(error, this);
        }

        private void Finish()
        {
            var run = _run;
            if (run?.Result == null || run.OpeningPanel || run.Finishing) return;
            run.Finishing = true;
            LastTutorial = run.Definition ? run.Definition.name : run.InitialAddress;
            LastResult = run.Result;
            try
            {
                if (run.Tree)
                {
                    run.Tree.OnBehaviorEnd -= OnTreeEnded;
                    try { run.Tree.DisableBehavior(); }
                    finally { Destroy(run.Tree.gameObject); }
                }
            }
            catch (Exception error) { Debug.LogException(error, this); }
            finally
            {
                try
                {
                    if (run.Panel && run.Panel.gameObject.activeSelf) run.UIManager.ClosePanel<PnlTutorial>();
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
                        run.Completion.TrySetResult(run.Result.Value);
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
                var phase = UnityEngine.Input.GetTouch(i).phase;
                if (phase == UnityEngine.TouchPhase.Began || phase == UnityEngine.TouchPhase.Moved) return true;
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
                    if (touch.press.wasPressedThisFrame || touch.press.isPressed && touch.delta.ReadValue().sqrMagnitude > 0f)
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
    }
}
