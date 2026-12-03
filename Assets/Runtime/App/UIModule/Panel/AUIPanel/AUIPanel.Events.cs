namespace Yuki
{
    public partial class AUIPanel : IAUIPanelEvents
    {
        void IAUIPanelEvents.CheckBtn_Button_onClick()
        {
            uiManager.ClosePanel<AUIPanel>();
        }
    }
}
