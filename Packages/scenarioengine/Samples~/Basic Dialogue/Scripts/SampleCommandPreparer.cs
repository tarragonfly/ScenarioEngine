using UnityEngine;

namespace ScenarioEngine.Samples.BasicDialogue
{
    [RequireComponent(typeof(ScenarioRunner))]
    public sealed class SampleCommandPreparer : MonoBehaviour, ICommandPreparer
    {
        [SerializeField] private BackgroundTint _background;

        private void Awake()
        {
            GetComponent<ScenarioRunner>().SetCommandPreparer(this);
        }

        public void PrepareCommand(CommandBase command)
        {
            if (command is CommandTintBackground tint) tint.UseBackground(_background);
        }
    }
}