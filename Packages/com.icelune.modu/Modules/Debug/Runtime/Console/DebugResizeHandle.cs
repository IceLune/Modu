#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.EventSystems;

namespace Modu.Diagnostics
{
    internal sealed class DebugResizeHandle : MonoBehaviour, IDragHandler
    {
        public void OnDrag(PointerEventData eventData)
        {
            var body = (RectTransform)transform.parent;
            var height = Mathf.Clamp(eventData.position.y / Screen.height, 0.05f, 0.73f);
            body.anchorMin = new Vector2(0, height);
        }
    }
}
#endif
