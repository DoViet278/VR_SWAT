using System;

namespace VRSwat.Tutorial
{
    public interface ITutorialTarget
    {
        event Action<ITutorialTarget> Knocked;   // gọi khi bia bị bắn hạ
    }
}