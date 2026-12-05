using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DeforestTheForest.Core
{
    /// <summary>
    /// Single entry point for polling input. Uses the Input System package when it is the active backend and falls back
    /// to the legacy Input Manager otherwise, so gameplay works with any "Active Input Handling" setting.
    /// </summary>
    public static class GameInput
    {
        private const float LookPixelsToAxis = 0.1f;
        private const float ScrollNotchPixels = 120f;
        private const float ScrollNotchAxis = 0.1f;

        public static Vector2 MoveAxis
        {
            get
            {
                float x = (GetKey(KeyCode.D) || GetKey(KeyCode.RightArrow) ? 1f : 0f) - (GetKey(KeyCode.A) || GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                float y = (GetKey(KeyCode.W) || GetKey(KeyCode.UpArrow) ? 1f : 0f) - (GetKey(KeyCode.S) || GetKey(KeyCode.DownArrow) ? 1f : 0f);
                return new Vector2(x, y);
            }
        }

        public static Vector2 LookDelta
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                Mouse mouse = Mouse.current;
                return mouse != null ? mouse.delta.ReadValue() * LookPixelsToAxis : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return new Vector2(ReadLegacyAxis("Mouse X"), ReadLegacyAxis("Mouse Y"));
#else
                return Vector2.zero;
#endif
            }
        }

        public static float ScrollAxis
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                Mouse mouse = Mouse.current;
                if (mouse == null)
                {
                    return 0f;
                }

                float y = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(y) < 0.0001f)
                {
                    return 0f;
                }

                // Windows often reports ±120 per notch; some backends report ±1 (or small floats).
                // Normalize to a stable ±ScrollNotchAxis so UI zoom thresholds stay reliable.
                if (Mathf.Abs(y) >= ScrollNotchPixels * 0.5f)
                {
                    return Mathf.Sign(y) * ScrollNotchAxis * (Mathf.Abs(y) / ScrollNotchPixels);
                }

                return Mathf.Sign(y) * ScrollNotchAxis;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return ReadLegacyAxis("Mouse ScrollWheel");
#else
                return 0f;
#endif
            }
        }

        public static Vector2 MousePosition
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                Mouse mouse = Mouse.current;
                return mouse != null ? mouse.position.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return Input.mousePosition;
#else
                return Vector2.zero;
#endif
            }
        }

        public static bool GetKey(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && TryMapKey(code, out Key key) && keyboard[key].isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(code);
#else
            return false;
#endif
        }

        public static bool GetKeyDown(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && TryMapKey(code, out Key key) && keyboard[key].wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(code);
#else
            return false;
#endif
        }

        public static bool GetMouseButton(int button)
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && MapMouseButton(mouse, button).isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButton(button);
#else
            return false;
#endif
        }

        public static bool GetMouseButtonDown(int button)
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && MapMouseButton(mouse, button).wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButtonDown(button);
#else
            return false;
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private static UnityEngine.InputSystem.Controls.ButtonControl MapMouseButton(Mouse mouse, int button)
        {
            switch (button)
            {
                case 1: return mouse.rightButton;
                case 2: return mouse.middleButton;
                default: return mouse.leftButton;
            }
        }

        private static bool TryMapKey(KeyCode code, out Key key)
        {
            if (code >= KeyCode.A && code <= KeyCode.Z)
            {
                key = (Key)((int)Key.A + (code - KeyCode.A));
                return true;
            }

            if (code >= KeyCode.Alpha1 && code <= KeyCode.Alpha9)
            {
                key = (Key)((int)Key.Digit1 + (code - KeyCode.Alpha1));
                return true;
            }

            if (code >= KeyCode.F1 && code <= KeyCode.F12)
            {
                key = (Key)((int)Key.F1 + (code - KeyCode.F1));
                return true;
            }

            switch (code)
            {
                case KeyCode.Alpha0: key = Key.Digit0; return true;
                case KeyCode.Space: key = Key.Space; return true;
                case KeyCode.Tab: key = Key.Tab; return true;
                case KeyCode.Escape: key = Key.Escape; return true;
                case KeyCode.Return: key = Key.Enter; return true;
                case KeyCode.LeftShift: key = Key.LeftShift; return true;
                case KeyCode.RightShift: key = Key.RightShift; return true;
                case KeyCode.LeftControl: key = Key.LeftCtrl; return true;
                case KeyCode.UpArrow: key = Key.UpArrow; return true;
                case KeyCode.DownArrow: key = Key.DownArrow; return true;
                case KeyCode.LeftArrow: key = Key.LeftArrow; return true;
                case KeyCode.RightArrow: key = Key.RightArrow; return true;
                case KeyCode.BackQuote: key = Key.Backquote; return true;
                case KeyCode.Backspace: key = Key.Backspace; return true;
                default: key = Key.None; return false;
            }
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        private static float ReadLegacyAxis(string axis)
        {
            try
            {
                return Input.GetAxis(axis);
            }
            catch (System.ArgumentException)
            {
                return 0f;
            }
        }
#endif
    }
}
