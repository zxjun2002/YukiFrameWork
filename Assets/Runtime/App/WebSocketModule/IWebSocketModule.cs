using System;
using Cysharp.Threading.Tasks;

namespace Yuki
{
    public interface IWebSocketModule : IDisposable
    {
        bool IsConnected { get; }
        event Action<string> MessageReceived;

        UniTask ConnectAsync(string url);
        void Send(string message);
        void Disconnect();
    }
}
