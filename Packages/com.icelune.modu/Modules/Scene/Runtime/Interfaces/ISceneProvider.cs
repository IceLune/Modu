using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>场景来源适配器。由调用方选择构建内场景或外部包。</summary>
    public interface ISceneProvider
    {
        /// <summary>开始异步加载。allowActivation 为 false 时，必须等待 AllowActivation 才能完成激活。</summary>
        ISceneOperation BeginLoad(string location, LoadSceneMode mode, bool allowActivation);
    }
}
