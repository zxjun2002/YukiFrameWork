namespace Yuki.Guide
{
    public interface ICondition
    {
        bool CanRun(GuideContext context);
    }
}
