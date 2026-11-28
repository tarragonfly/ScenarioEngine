using System;

using UnityEngine;

namespace ScenarioEngine
{
    /// <summary>Calls every subscriber of an event in turn. One that throws is logged under the owner's tag and the rest still run.</summary>
    internal static class ScenarioSubscribers
    {
        internal static void InvokeEach<TDelegate>(TDelegate callbacks, Action<TDelegate> invoke, string ownerTag, string eventName)
            where TDelegate : Delegate
        {
            if (callbacks == null) return;
            Delegate[] subscribers = callbacks.GetInvocationList();
            for (int subscriberIndex = 0; subscriberIndex < subscribers.Length; subscriberIndex++)
            {
                try { invoke((TDelegate)subscribers[subscriberIndex]); }
                catch (Exception exception) { Debug.LogError($"[{ownerTag}] {eventName} subscriber threw: {exception}"); }
            }
        }
    }
}