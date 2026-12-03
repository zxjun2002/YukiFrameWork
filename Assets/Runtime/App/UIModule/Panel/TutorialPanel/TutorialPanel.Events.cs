namespace Yuki.Guide
{
    public partial class TutorialPanel : ITutorialPanelEvents
    {
        void ITutorialPanelEvents.ContinueBtn_Button_onClick()
        {
            View?.TriggerTipContinue();
        }

        void ITutorialPanelEvents.SkipBtn_Button_onClick()
        {
            _onSkip?.Invoke();
        }
    }
}
