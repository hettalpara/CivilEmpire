using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Phase1
{
    public readonly struct Phase1FocusChangedEvent : IGameEvent
    {
        public readonly InteractableObject Target;
        public Phase1FocusChangedEvent(InteractableObject target) => Target = target;
    }

    public readonly struct Phase1ObjectInteractedEvent : IGameEvent
    {
        public readonly InteractableObject Target;
        public Phase1ObjectInteractedEvent(InteractableObject target) => Target = target;
    }

    /// <summary>
    /// Reusable interaction component for world objects (empty land plot, signboards,
    /// construction equipment, material stacks, boundary gates, and trees).
    /// </summary>
    public sealed class InteractableObject : MonoBehaviour, IWorldInteractable
    {
        [Header("Object Details")]
        [SerializeField] private string objectName = "Construction Object";
        [SerializeField] private string category = "Site Asset";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Inspect this construction-site object.";
        [SerializeField] private string technicalSpecs = "Status: Ready";
        [SerializeField] private float interactionRadius = 4.0f;

        [Header("Land Plot & Navigation Metadata")]
        [SerializeField] private bool isLandPlot;
        [SerializeField] private string plotCode = "";
        [SerializeField] private string targetSceneName = "";

        public string ObjectName => objectName;
        public string Category => category;
        public string Description => description;
        public string TechnicalSpecs => technicalSpecs;
        public float InteractionRadius => interactionRadius;
        public bool IsLandPlot => isLandPlot;
        public string PlotCode => plotCode;
        public string TargetSceneName => targetSceneName;
        public string InteractionPrompt => $"Inspect {objectName} ({category})";
        public int TimesInspected { get; private set; }

        public void Configure(string title, string cat, string desc, string specs, float radius = 4.0f)
        {
            objectName = title;
            category = cat;
            description = desc;
            technicalSpecs = specs;
            interactionRadius = radius;
        }

        public void ConfigurePlot(string code, string title, string cat, string desc, string specs, float radius = 12.5f)
        {
            isLandPlot = true;
            plotCode = code;
            Configure(title, cat, desc, specs, radius);
        }

        public void ConfigureScenePortal(string sceneName, string title, string cat, string desc, string specs, float radius = 4.5f)
        {
            targetSceneName = sceneName;
            Configure(title, cat, desc, specs, radius);
        }

        public void Interact(GameObject interactor)
        {
            TimesInspected++;
            EventBus.Publish(new Phase1ObjectInteractedEvent(this));
        }
    }
}
