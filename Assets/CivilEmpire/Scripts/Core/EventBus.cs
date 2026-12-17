using System;
using System.Collections.Generic;

namespace CivilEmpire.Core
{
    public interface IGameEvent { }

    public static class EventBus
    {
        private static readonly Dictionary<Type, List<Delegate>> Subscribers = new();

        public static void Subscribe<T>(Action<T> handler) where T : IGameEvent
        {
            var type = typeof(T);
            if (!Subscribers.TryGetValue(type, out var list))
            {
                list = new List<Delegate>();
                Subscribers[type] = list;
            }
            if (!list.Contains(handler))
            {
                list.Add(handler);
            }
        }

        public static void Unsubscribe<T>(Action<T> handler) where T : IGameEvent
        {
            var type = typeof(T);
            if (Subscribers.TryGetValue(type, out var list))
            {
                list.Remove(handler);
            }
        }

        public static void Publish<T>(T evt) where T : IGameEvent
        {
            var type = typeof(T);
            if (!Subscribers.TryGetValue(type, out var list) || list.Count == 0)
            {
                return;
            }

            // Copy to avoid mutation during dispatch
            var snapshot = list.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i] is Action<T> callback)
                {
                    callback.Invoke(evt);
                }
            }
        }

        public static void ClearAll()
        {
            Subscribers.Clear();
        }
    }
}
