using System;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    public sealed class StageSlot
    {
        [SerializeField]
        [Tooltip("The slot name @char uses with at:, one of the stage slots in Scenario Engine's configuration.")]
        private string _name;

        [SerializeField]
        [Tooltip("Where a character in this slot stands.")]
        private Transform _anchor;

        public string Name => _name;
        public Transform Anchor => _anchor;
    }
}