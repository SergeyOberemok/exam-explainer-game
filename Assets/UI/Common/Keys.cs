using UnityEngine.InputSystem;

namespace ExamCards.UI
{
    /// <summary>This frame's key presses. Everything is false on a device without a keyboard.</summary>
    static class Keys
    {
        public static bool Escape => Pressed(Key.Escape);

        public static bool Enter => Pressed(Key.Enter) || Pressed(Key.NumpadEnter);

        /// <summary>Enter or Space: the keys that go on.</summary>
        public static bool Next => Enter || Pressed(Key.Space);

        /// <summary>1 for ↓, -1 for ↑, 0 for neither.</summary>
        public static int Vertical => Pressed(Key.DownArrow) ? 1 : Pressed(Key.UpArrow) ? -1 : 0;

        /// <summary>1 for →, -1 for ←, 0 for neither.</summary>
        public static int Horizontal => Pressed(Key.RightArrow) ? 1 : Pressed(Key.LeftArrow) ? -1 : 0;

        public static bool Pressed(Key key)
        {
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard[key].wasPressedThisFrame;
        }

        /// <summary>The index of a number key 1–9 (row or numpad) below <paramref name="count"/>, or -1.</summary>
        public static int Digit(int count)
        {
            for (var i = 0; i < count && i < 9; i++)
            {
                if (Pressed(Key.Digit1 + i) || Pressed(Key.Numpad1 + i))
                    return i;
            }
            return -1;
        }
    }
}
