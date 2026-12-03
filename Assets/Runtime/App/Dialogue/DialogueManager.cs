using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Lean.Localization;
using Sirenix.OdinInspector;
using Subtegral.DialogueSystem.DataContainers;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

namespace Yuki.Dialogue
{
    public enum DialogueResult
    {
        Completed,
        Cancelled,
        Busy,
        Failed
    }

    [AddComponentMenu("Yuki/Dialogue Manager")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-500)]
    public sealed class DialogueManager : MonoBehaviour
    {
        private sealed class Run
        {
            public string Address;
            public DialogueContainer Container;
            public AsyncOperationHandle<DialogueContainer> Asset;
            public DialoguePanel Panel;
            public IReadOnlyDictionary<string, string> Variables;
            public Action<string> OnEvent;
            public CancellationToken Cancellation;
            public readonly UniTaskCompletionSource<DialogueResult> Completion = new();
            public readonly List<NodeLinkData> CurrentLinks = new();
            public DialogueNodeData CurrentNode;
            public DialogueResult? Result;
            public int SceneHandle;
            public bool Started;
            public bool Finishing;
        }

        private DialoguePanel _panel;
        private Run _run;

        public static DialogueManager Instance { get; private set; }

        public event Action<string> OnDialogueStarted;
        public event Action<string> OnDialogueEvent;
        public event Action<string, DialogueResult> OnDialogueFinished;

        [ShowInInspector, ReadOnly, LabelText("正在播放对话")]
        public bool IsRunning => _run != null;

        [ShowInInspector, ReadOnly, LabelText("对话面板就绪")]
        public bool IsReady => _panel && _panel.isActiveAndEnabled;

        [ShowInInspector, ReadOnly, LabelText("当前对话")]
        public DialogueContainer CurrentDialogue => _run?.Container;

        public string CurrentDialogueKey => _run?.Container ? _run.Container.name : _run?.Address;

        internal static void AttachPanel(DialoguePanel panel)
        {
            if (!panel) return;
            if (!Instance) new GameObject(nameof(DialogueManager)).AddComponent<DialogueManager>();
            Instance._panel = panel;
        }

        internal static void DetachPanel(DialoguePanel panel)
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
                if (GetComponents<Component>().Length <= 2) Destroy(gameObject);
                else Destroy(this);
                return;
            }
            Instance = this;
            if (transform.parent) transform.SetParent(null, true);
            if (Application.isPlaying) DontDestroyOnLoad(gameObject);
        }

        private void OnDisable()
        {
            Cancel();
            Finish();
        }

        private void OnDestroy()
        {
            Cancel();
            Finish();
            if (Instance == this) Instance = null;
        }

        public UniTask<DialogueResult> PlayAsync(
            string address,
            IReadOnlyDictionary<string, string> variables = null,
            Action<string> onEvent = null,
            CancellationToken cancellation = default)
        {
            if (string.IsNullOrWhiteSpace(address))
                return UniTask.FromResult(DialogueResult.Failed);

            return Play(variables, onEvent, cancellation, run =>
            {
                run.Address = address;
                run.Asset = Addressables.LoadAssetAsync<DialogueContainer>(address);
            });
        }

        public UniTask<DialogueResult> PlayAsync(
            DialogueContainer container,
            IReadOnlyDictionary<string, string> variables = null,
            Action<string> onEvent = null,
            CancellationToken cancellation = default)
        {
            return Play(variables, onEvent, cancellation, run => StartContainer(run, container));
        }

        public void Cancel() => RequestStop(DialogueResult.Cancelled);

        private UniTask<DialogueResult> Play(
            IReadOnlyDictionary<string, string> variables,
            Action<string> onEvent,
            CancellationToken cancellation,
            Action<Run> start)
        {
            if (_run != null) return UniTask.FromResult(DialogueResult.Busy);
            if (Instance != this || !isActiveAndEnabled || cancellation.IsCancellationRequested)
                return UniTask.FromResult(DialogueResult.Cancelled);
            if (!_panel || !_panel.isActiveAndEnabled)
            {
                Debug.LogWarning("[Dialogue] 对话面板 DialoguePanel 尚未就绪，请先通过 UI 模块打开 DialoguePanel。", this);
                return UniTask.FromResult(DialogueResult.Cancelled);
            }

            var run = new Run
            {
                Panel = _panel,
                Variables = variables,
                OnEvent = onEvent,
                Cancellation = cancellation,
                SceneHandle = SceneManager.GetActiveScene().handle
            };
            _run = run;
            try { start(run); }
            catch (Exception error) { Fail(error); }
            if (run.Result.HasValue) Finish();
            return run.Completion.Task;
        }

        private void StartContainer(Run run, DialogueContainer container)
        {
            if (!container) throw new InvalidOperationException("对话资源为空。");
            run.Container = container;

            string entryTarget = FindEntryTargetGuid(container);
            if (string.IsNullOrEmpty(entryTarget))
            {
                RequestStop(DialogueResult.Completed);
                return;
            }

            run.Panel.Begin();
            run.Started = true;
            OnDialogueStarted?.Invoke(container.name);
            EnterNode(run, entryTarget);
        }

        private void EnterNode(Run run, string nodeGuid)
        {
            if (run.Result.HasValue) return;
            var node = FindNode(run.Container, nodeGuid);
            if (node == null)
            {
                RequestStop(DialogueResult.Completed);
                return;
            }

            run.CurrentNode = node;
            if (!string.IsNullOrEmpty(node.EventKey))
            {
                run.OnEvent?.Invoke(node.EventKey);
                OnDialogueEvent?.Invoke(node.EventKey);
                if (run.Result.HasValue) return;
            }

            string speaker = ResolveSpeaker(run.Container, node);
            string line = FormatText(run, node.DialogueText);

            run.CurrentLinks.Clear();
            var links = run.Container.NodeLinks;
            for (int i = 0; i < links.Count; i++)
                if (links[i].BaseNodeGUID == node.NodeGUID)
                    run.CurrentLinks.Add(links[i]);

            List<string> choices = null;
            if (run.CurrentLinks.Count > 0)
            {
                choices = new List<string>(run.CurrentLinks.Count);
                for (int i = 0; i < run.CurrentLinks.Count; i++)
                    choices.Add(FormatText(run, run.CurrentLinks[i].PortName));
            }

            run.Panel.ShowNode(speaker, node.Portrait, line, choices, index => OnSelectChoice(run, index));
        }

        private void OnSelectChoice(Run run, int index)
        {
            if (_run != run || run.Result.HasValue) return;
            try
            {
                if (index < 0 || index >= run.CurrentLinks.Count)
                {
                    RequestStop(DialogueResult.Completed);
                    Finish();
                    return;
                }
                string nextGuid = run.CurrentLinks[index].TargetNodeGUID;
                EnterNode(run, nextGuid);
                if (run.Result.HasValue) Finish();
            }
            catch (Exception error)
            {
                Fail(error);
                Finish();
            }
        }

        private void Update()
        {
            var run = _run;
            if (run == null || run.Result.HasValue) return;
            try
            {
                if (run.Cancellation.IsCancellationRequested || SceneManager.GetActiveScene().handle != run.SceneHandle)
                {
                    Cancel();
                    Finish();
                    return;
                }
                if (!run.Container)
                {
                    if (!run.Asset.IsValid() || !run.Asset.IsDone) return;
                    if (run.Asset.Status != AsyncOperationStatus.Succeeded)
                        throw new InvalidOperationException("无法加载对话资源。", run.Asset.OperationException);
                    StartContainer(run, run.Asset.Result);
                    if (run.Result.HasValue) Finish();
                }
            }
            catch (Exception error)
            {
                Fail(error);
                Finish();
            }
        }

        private void RequestStop(DialogueResult result)
        {
            if (_run != null && !_run.Result.HasValue) _run.Result = result;
        }

        private void Fail(Exception error)
        {
            RequestStop(DialogueResult.Failed);
            Debug.LogException(error, this);
        }

        private void Finish()
        {
            var run = _run;
            if (run?.Result == null || run.Finishing) return;
            run.Finishing = true;
            var result = run.Result.Value;
            string key = run.Container ? run.Container.name : run.Address;
            try
            {
                if (run.Panel) run.Panel.End();
            }
            catch (Exception error) { Debug.LogException(error, this); }
            finally
            {
                try
                {
                    if (run.Asset.IsValid()) Addressables.Release(run.Asset);
                }
                finally
                {
                    _run = null;
                    if (run.Started && !string.IsNullOrEmpty(key))
                        OnDialogueFinished?.Invoke(key, result);
                    run.Completion.TrySetResult(result);
                }
            }
        }

        private static string FindEntryTargetGuid(DialogueContainer container)
        {
            if (container.NodeLinks == null || container.NodeLinks.Count == 0) return null;
            var nodeGuids = new HashSet<string>(StringComparer.Ordinal);
            if (container.DialogueNodeData != null)
            {
                for (int i = 0; i < container.DialogueNodeData.Count; i++)
                    nodeGuids.Add(container.DialogueNodeData[i].NodeGUID);
            }
            for (int i = 0; i < container.NodeLinks.Count; i++)
            {
                if (!nodeGuids.Contains(container.NodeLinks[i].BaseNodeGUID))
                    return container.NodeLinks[i].TargetNodeGUID;
            }
            return container.NodeLinks[0].TargetNodeGUID;
        }

        private static DialogueNodeData FindNode(DialogueContainer container, string guid)
        {
            if (string.IsNullOrEmpty(guid) || container.DialogueNodeData == null) return null;
            for (int i = 0; i < container.DialogueNodeData.Count; i++)
                if (container.DialogueNodeData[i].NodeGUID == guid)
                    return container.DialogueNodeData[i];
            return null;
        }

        private static string ResolveSpeaker(DialogueContainer container, DialogueNodeData node)
        {
            if (!string.IsNullOrWhiteSpace(node.Speaker)) return Localize(node.Speaker);
            if (container.CommentBlockData != null)
            {
                for (int i = 0; i < container.CommentBlockData.Count; i++)
                {
                    var block = container.CommentBlockData[i];
                    if (block.ChildNodes != null && block.ChildNodes.Contains(node.NodeGUID) &&
                        !string.IsNullOrWhiteSpace(block.Title))
                        return Localize(block.Title);
                }
            }
            return string.Empty;
        }

        private static string FormatText(Run run, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string text = Localize(raw);
            if (run.Variables != null)
            {
                foreach (var pair in run.Variables)
                    text = text.Replace($"[{pair.Key}]", pair.Value ?? string.Empty);
            }
            var exposed = run.Container?.ExposedProperties;
            if (exposed != null)
            {
                for (int i = 0; i < exposed.Count; i++)
                {
                    var prop = exposed[i];
                    if (string.IsNullOrEmpty(prop.PropertyName)) continue;
                    if (run.Variables != null && run.Variables.ContainsKey(prop.PropertyName)) continue;
                    text = text.Replace($"[{prop.PropertyName}]", prop.PropertyValue ?? string.Empty);
                }
            }
            return text;
        }

        private static string Localize(string keyOrText)
        {
            if (string.IsNullOrEmpty(keyOrText)) return string.Empty;
            return LeanLocalization.GetTranslationText(keyOrText, keyOrText);
        }
    }
}
