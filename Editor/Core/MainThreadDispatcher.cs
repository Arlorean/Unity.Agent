using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using UnityEditor;

namespace UnityAgent
{
    /// <summary>Runs actions on the Editor main thread from background tasks.</summary>
    [InitializeOnLoad]
    public static class MainThreadDispatcher
    {
        static readonly ConcurrentQueue<Action> s_Queue = new ConcurrentQueue<Action>();
        static readonly int s_MainThreadId;

        static MainThreadDispatcher()
        {
            s_MainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            AssistantPaths.WarmUp();
            EditorApplication.update += Drain;
        }

        public static bool IsMainThread => System.Threading.Thread.CurrentThread.ManagedThreadId == s_MainThreadId;

        public static void Post(Action action)
        {
            if (action != null) s_Queue.Enqueue(action);
        }

        /// <summary>Runs <paramref name="func"/> on the main thread and returns its result to the caller.</summary>
        public static Task<T> Run<T>(Func<T> func)
        {
            var tcs = new TaskCompletionSource<T>();
            Post(() =>
            {
                try { tcs.SetResult(func()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            return tcs.Task;
        }

        static void Drain()
        {
            int budget = 256;
            while (budget-- > 0 && s_Queue.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception ex) { AssistantLog.Error("Main-thread action failed", ex); }
            }
        }
    }
}
