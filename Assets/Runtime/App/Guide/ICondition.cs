namespace Yuki.Guide
{
    public interface ICondition
    {
        string Desc { get; }
        bool CanRun(GuideContext context);
    }
}
