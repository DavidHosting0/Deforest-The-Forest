using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Adds the UI input module that matches the active input backend to the EventSystem on this object.
    /// </summary>
    [RequireComponent(typeof(EventSystem))]
    public class UiInputModuleBootstrap : MonoBehaviour
    {
        private void Awake()
        {
#if ENABLE_INPUT_SYSTEM
            if (GetComponent<InputSystemUIInputModule>() == null)
            {
                InputSystemUIInputModule module = gameObject.AddComponent<InputSystemUIInputModule>();
                module.AssignDefaultActions();
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (GetComponent<StandaloneInputModule>() == null)
            {
                gameObject.AddComponent<StandaloneInputModule>();
            }
#endif
        }
    }
}
