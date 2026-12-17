using UnityEngine;

namespace CivilEmpire.Core
{
    /// <summary>
    /// Shared interaction contract implemented across Phase 1 props and CivilCity world systems.
    /// </summary>
    public interface IWorldInteractable
    {
        string InteractionPrompt { get; }
        void Interact(GameObject interactor);
    }

    public readonly struct PlayerProfileChangedEvent : IGameEvent
    {
        public readonly string PlayerName;
        public readonly int Level;
        public readonly int TotalXp;
        public readonly PlayerRole Role;
        public readonly string LocationName;

        public PlayerProfileChangedEvent(string playerName, int level, int totalXp, PlayerRole role, string locationName)
        {
            PlayerName = playerName;
            Level = level;
            TotalXp = totalXp;
            Role = role;
            LocationName = locationName;
        }
    }
}
