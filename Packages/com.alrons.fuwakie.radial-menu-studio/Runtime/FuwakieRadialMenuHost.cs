using UnityEngine;

namespace VrcRadialMenuStudio
{
    /// <summary>
    /// Лёгкий EditorOnly-якорь для отображения VRC Radial Menu Studio прямо в Inspector (как Gesture Manager).
    /// Размещается в корне сцены с тегом EditorOnly — VRChat SDK полностью игнорирует этот объект при загрузке аватара.
    /// Помести этот файл в Assets/VrcRadialMenuStudio/Runtime/ (НЕ в папку Editor!).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("VRC Radial Menu Studio/Fuwakie Radial Menu Host")]
    public class FuwakieRadialMenuHost : MonoBehaviour
    {
        [HideInInspector]
        public GameObject targetAvatar;
    }
}