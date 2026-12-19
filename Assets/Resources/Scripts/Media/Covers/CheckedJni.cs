using System;
using Unity.Collections;
using UnityEngine;

namespace AmblyoBye.Media
{
    /// <summary>
    /// JNI calls that turn a Java exception into a C# one. After an exception JNI allows hardly any other call before it has
    /// been cleared, so every call is checked.
    /// </summary>
    /// <remarks>
    /// Raw AndroidJNI on purpose: AndroidJavaObject and AndroidJavaClass depend on a static constructor that looks up a class
    /// of the app. A thread that was attached by native code only finds the classes of Android itself, and a static
    /// constructor that has failed once stays broken for the whole app.
    /// </remarks>
    internal static class CheckedJni
    {
        private const int FrameCapacity = 32;

        private static readonly jvalue[] NoArguments = new jvalue[0];

        /// <summary>Every local reference that is made from here on is released by <see cref="PopFrame"/>.</summary>
        public static void PushFrame()
        {
            int result = AndroidJNI.PushLocalFrame(FrameCapacity);
            ThrowPending();
            if (result != 0)
            {
                throw new InvalidOperationException("no room for Java references");
            }
        }

        public static void PopFrame()
        {
            AndroidJNI.ExceptionClear();
            AndroidJNI.PopLocalFrame(IntPtr.Zero);
        }

        /// <summary>A global reference, for <see cref="DeleteGlobal"/>.</summary>
        public static IntPtr FindClass(string name)
        {
            return ToGlobal(Check(AndroidJNI.FindClass(name), name));
        }

        public static IntPtr FindMethod(IntPtr type, string name, string signature)
        {
            return Check(AndroidJNI.GetMethodID(type, name, signature), name);
        }

        public static IntPtr FindStaticMethod(IntPtr type, string name, string signature)
        {
            return Check(AndroidJNI.GetStaticMethodID(type, name, signature), name);
        }

        /// <summary>Value of a static field as a global reference, for <see cref="DeleteGlobal"/>.</summary>
        public static IntPtr ReadConstant(string type, string name)
        {
            IntPtr typeReference = Check(AndroidJNI.FindClass(type), type);
            IntPtr field = Check(AndroidJNI.GetStaticFieldID(typeReference, name, "L" + type + ";"), name);
            return ToGlobal(Check(AndroidJNI.GetStaticObjectField(typeReference, field), name));
        }

        public static void DeleteGlobal(ref IntPtr reference)
        {
            if (reference != IntPtr.Zero)
            {
                AndroidJNI.DeleteGlobalRef(reference);
                reference = IntPtr.Zero;
            }
        }

        public static IntPtr New(IntPtr type, IntPtr constructor, params jvalue[] arguments)
        {
            return Check(AndroidJNI.NewObject(type, constructor, arguments), "constructor");
        }

        public static IntPtr NewText(string text)
        {
            return Check(AndroidJNI.NewString(text), "string");
        }

        /// <summary>A Java view of native memory, which has to stay allocated while Java uses it.</summary>
        public static IntPtr NewBuffer(NativeArray<byte> memory)
        {
            return Check(AndroidJNI.NewDirectByteBuffer(memory), "buffer");
        }

        public static void CallVoid(IntPtr target, IntPtr method, params jvalue[] arguments)
        {
            AndroidJNI.CallVoidMethod(target, method, arguments);
            ThrowPending();
        }

        public static int CallInt(IntPtr target, IntPtr method)
        {
            int result = AndroidJNI.CallIntMethod(target, method, NoArguments);
            ThrowPending();
            return result;
        }

        public static bool CallBoolean(IntPtr target, IntPtr method, params jvalue[] arguments)
        {
            bool result = AndroidJNI.CallBooleanMethod(target, method, arguments);
            ThrowPending();
            return result;
        }

        /// <summary>Zero when the method returned null.</summary>
        public static IntPtr CallObject(IntPtr target, IntPtr method, params jvalue[] arguments)
        {
            IntPtr result = AndroidJNI.CallObjectMethod(target, method, arguments);
            ThrowPending();
            return result;
        }

        /// <summary>Zero when the method returned null.</summary>
        public static IntPtr CallStaticObject(IntPtr type, IntPtr method, params jvalue[] arguments)
        {
            IntPtr result = AndroidJNI.CallStaticObjectMethod(type, method, arguments);
            ThrowPending();
            return result;
        }

        public static void CallStaticVoid(IntPtr type, IntPtr method, params jvalue[] arguments)
        {
            AndroidJNI.CallStaticVoidMethod(type, method, arguments);
            ThrowPending();
        }

        /// <summary>Null when the method returned null.</summary>
        public static string CallText(IntPtr target, IntPtr method, params jvalue[] arguments)
        {
            IntPtr result = CallObject(target, method, arguments);
            return result == IntPtr.Zero ? null : AndroidJNI.GetStringChars(result);
        }

        /// <summary>For cleaning up: works after a failure, ignores zero and never throws.</summary>
        public static void CallQuietly(IntPtr target, IntPtr method)
        {
            if (target != IntPtr.Zero)
            {
                AndroidJNI.ExceptionClear();
                AndroidJNI.CallVoidMethod(target, method, NoArguments);
                AndroidJNI.ExceptionClear();
            }
        }

        public static jvalue Object(IntPtr value)
        {
            return new jvalue { l = value };
        }

        public static jvalue Int(int value)
        {
            return new jvalue { i = value };
        }

        public static jvalue Long(long value)
        {
            return new jvalue { j = value };
        }

        public static jvalue Bool(bool value)
        {
            return new jvalue { z = value };
        }

        private static IntPtr ToGlobal(IntPtr local)
        {
            IntPtr global = AndroidJNI.NewGlobalRef(local);
            AndroidJNI.DeleteLocalRef(local);
            return Check(global, "global reference");
        }

        private static IntPtr Check(IntPtr result, string what)
        {
            ThrowPending();
            if (result == IntPtr.Zero)
            {
                throw new InvalidOperationException("Java returned nothing: " + what);
            }

            return result;
        }

        private static void ThrowPending()
        {
            IntPtr exception = AndroidJNI.ExceptionOccurred();
            if (exception != IntPtr.Zero)
            {
                AndroidJNI.ExceptionClear();
                string text = Describe(exception);
                AndroidJNI.DeleteLocalRef(exception);
                throw new InvalidOperationException(text);
            }
        }

        private static string Describe(IntPtr exception)
        {
            string description = null;
            IntPtr type = AndroidJNI.GetObjectClass(exception);
            IntPtr method = AndroidJNI.GetMethodID(type, "toString", "()Ljava/lang/String;");
            if (method != IntPtr.Zero)
            {
                IntPtr text = AndroidJNI.CallObjectMethod(exception, method, NoArguments);
                if (text != IntPtr.Zero)
                {
                    description = AndroidJNI.GetStringChars(text);
                    AndroidJNI.DeleteLocalRef(text);
                }
            }

            AndroidJNI.ExceptionClear();
            AndroidJNI.DeleteLocalRef(type);
            return description ?? "unknown Java exception";
        }
    }
}
