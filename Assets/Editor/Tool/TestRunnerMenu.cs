using UnityEditor;

namespace Yuki.Editor.Tool
{
    internal static class TestRunnerMenu
    {
        [MenuItem("Tool/单元测试 (Test Runner)", priority = 100)]
        private static void OpenTestRunner()
        {
            EditorApplication.ExecuteMenuItem("Window/General/Test Runner");
        }
    }
}
