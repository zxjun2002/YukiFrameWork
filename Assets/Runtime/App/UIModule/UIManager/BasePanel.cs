using MIKUFramework.IOC;
using UnityEngine;
using UnityEngine.Scripting;

[Preserve]
public abstract class BasePanel: MonoBehaviour
{
    private Canvas canvas;
    private UIBinderBase _uiBinder;

    protected T GetBinder<T>() where T : UIBinderBase
    {
        if (_uiBinder == null) _uiBinder = GetComponent<UIBinderBase>();
        return _uiBinder as T;
    }

    internal void BindUIBinder()
    {
        if (_uiBinder == null) _uiBinder = GetComponent<UIBinderBase>();
        if (_uiBinder != null) _uiBinder.Bind(this);
    }

    internal void UnbindUIBinder()
    {
        if (_uiBinder == null) _uiBinder = GetComponent<UIBinderBase>();
        if (_uiBinder != null) _uiBinder.Unbind();
    }

    //子类用于重写的初始化函数,abstract代表必须重写
    public virtual void Init(Camera uiCamera)
    {
        IoCHelper.Instance.Inject(this);
        _uiBinder = GetComponent<UIBinderBase>();
        canvas = transform.Find("Canvas").GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = uiCamera;
    }
    //子类用于重写的显示时函数
    public virtual void OnShow(BasePanelArg arg = null)
    {
        BindUIBinder();
    }
    //子类用于重写的关闭时函数
    public virtual void OnClose()
    {
        UnbindUIBinder();
    }

    #region 业务代码
    public void OpenPanel()
    {
        gameObject.SetActive(true);
    }

    public void SetPanelOrder(int sortinglayer)
    {
        canvas.sortingOrder = sortinglayer;
    }
    public void ClosePanel()
    {
        gameObject.SetActive(false);
    }
    #endregion
}

[Preserve]
public abstract class BasePanel<TBinder> : BasePanel where TBinder : UIBinderBase
{
    [Preserve]
    protected TBinder Binder => GetBinder<TBinder>();
}

[Preserve]
public abstract class BasePanel<TBinder, TArg> : BasePanel<TBinder>
    where TBinder : UIBinderBase
    where TArg : class, BasePanelArg
{
    [Preserve]
    public sealed override void OnShow(BasePanelArg arg = null)
    {
        base.OnShow(arg);
        if (arg != null && arg is not TArg)
        {
            Debug.LogError($"[{GetType().Name}] 打开参数类型不匹配：期望 {typeof(TArg).Name}，实际为 {arg.GetType().Name}。", this);
            return;
        }
        OnShow(arg as TArg);
    }

    [Preserve]
    protected virtual void OnShow(TArg arg) { }
}

[Preserve]
public interface BasePanelArg //用于实现打开界面时一些自定义参数
{

}

// HybridCLR / IL2CPP 防裁剪与 AOT 引用型共享泛型锚点：
// 强制主包保留 UIBinderBase / BasePanel<TBinder> / BasePanel<TBinder, TArg> 及其共享泛型虚表，
// 确保即使打主包时还没有热更面板用到 BasePanel<TBinder, TArg>，后续热更补丁新增时也不会触发裁剪缺失或 AOT 泛型报错。
[Preserve]
internal static class UIPanelAotGenericAnchor
{
    [Preserve]
    private sealed class DummyBinder : UIBinderBase
    {
        protected override void OnBind(BasePanel panel) { }
        protected override void OnUnbind() { }
    }

    [Preserve]
    private sealed class DummyArg : BasePanelArg { }

    [Preserve]
    private sealed class DummyPanel : BasePanel<DummyBinder>
    {
        [Preserve]
        public DummyBinder Touch() => Binder;
    }

    [Preserve]
    private sealed class DummyArgPanel : BasePanel<DummyBinder, DummyArg>
    {
        [Preserve]
        public DummyBinder Touch() => Binder;

        protected override void OnShow(DummyArg arg) { }
    }

    [Preserve]
    private static void EnsureAotGenerics()
    {
        DummyPanel panel = null;
        DummyArgPanel argPanel = null;
        _ = panel?.Touch();
        _ = argPanel?.Touch();
        argPanel?.OnShow(new DummyArg());
    }
}