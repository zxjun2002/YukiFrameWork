using UnityEngine;
using UnityEngine.Scripting;

[Preserve]
public abstract class UIBinderBase : MonoBehaviour
{
    private bool _eventsBound;

    public bool IsEventsBound => _eventsBound;

    internal void Bind(BasePanel panel)
    {
        if (_eventsBound || panel == null) return;
        _eventsBound = true;
        OnBind(panel);
    }

    internal void Unbind()
    {
        if (!_eventsBound) return;
        _eventsBound = false;
        OnUnbind();
    }

    protected abstract void OnBind(BasePanel panel);

    protected abstract void OnUnbind();

    private void OnDestroy()
    {
        Unbind();
    }
}
