using System;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Raises events so that an exception in one listener is logged and neither keeps the event from the other listeners nor
    /// interrupts the sender, which may be in the middle of opening a movie or publishing a scan.
    /// </summary>
    internal static class SafeEvent
    {
        public static void Raise(Action handlers)
        {
            if (handlers == null)
            {
                return;
            }

            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }

        public static void Raise<T>(Action<T> handlers, T argument)
        {
            if (handlers == null)
            {
                return;
            }

            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<T>)handler)(argument);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }
    }
}
