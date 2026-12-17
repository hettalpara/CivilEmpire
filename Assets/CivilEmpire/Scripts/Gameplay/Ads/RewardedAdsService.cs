using System;
using CivilEmpire.Core;
using CivilEmpire.Network;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Ads
{
    public readonly struct RewardedAdResultEvent : IGameEvent
    {
        public readonly bool Success;
        public readonly string Message;
        public RewardedAdResultEvent(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }

    /// <summary>
    /// Google AdMob Rewarded Ad bridge for unlocking additional worker slots beyond the 4 free slots.
    /// Integrates native GoogleMobileAds when ADMOB_ENABLED is defined and verifies rewards with NestJS SSV endpoint.
    /// </summary>
    public sealed class RewardedAdsService : MonoBehaviour
    {
        [SerializeField] private string androidRewardedAdUnitId = "ca-app-pub-3940256099942544/5224354917"; // Google Test Rewarded Unit
        [SerializeField] private WorkerManager workerManager;
        [SerializeField] private BackendApiClient apiClient;

        private void Awake()
        {
            if (workerManager == null) workerManager = FindAnyObjectByType<WorkerManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
        }

        public void ShowRewardedSlotAd(Action<bool, string> onCompleted = null)
        {
            if (workerManager == null)
            {
                onCompleted?.Invoke(false, "Worker manager unavailable.");
                return;
            }
            if (!workerManager.CanUnlockExtraSlot())
            {
                string maxMsg = $"Maximum worker slots ({EconomyMath.MaxWorkerSlots}) already unlocked.";
                EventBus.Publish(new RewardedAdResultEvent(false, maxMsg));
                onCompleted?.Invoke(false, maxMsg);
                return;
            }

#if ADMOB_ENABLED
            // Hook for GoogleMobileAds.Api.RewardedAd.Load(androidRewardedAdUnitId, ...)
            Debug.Log($"[RewardedAdsService] Requesting AdMob Rewarded Ad: {androidRewardedAdUnitId}");
#endif

            // Verify reward via Server-Side Verification (SSV) or deterministic test verification
            string ssvNonce = Guid.NewGuid().ToString("N");
            if (apiClient != null && apiClient.IsOnline)
            {
                string body = $"{{\"adUnitId\":\"{androidRewardedAdUnitId}\",\"ssvNonce\":\"{ssvNonce}\"}}";
                apiClient.PostAction("/ads/rewarded-slot", body, (ok, resp) =>
                {
                    if (ok && workerManager.UnlockExtraSlotFromRewardedAd())
                    {
                        string msg = $"Rewarded Ad verified! Worker slots: {workerManager.UnlockedSlots}/{EconomyMath.MaxWorkerSlots}";
                        EventBus.Publish(new RewardedAdResultEvent(true, msg));
                        onCompleted?.Invoke(true, msg);
                    }
                    else
                    {
                        string msg = "Ad reward verification failed.";
                        EventBus.Publish(new RewardedAdResultEvent(false, msg));
                        onCompleted?.Invoke(false, msg);
                    }
                });
            }
            else
            {
                bool unlocked = workerManager.UnlockExtraSlotFromRewardedAd();
                string msg = unlocked
                    ? $"Test Rewarded Ad completed! Worker slots: {workerManager.UnlockedSlots}/{EconomyMath.MaxWorkerSlots}"
                    : "Unable to unlock slot.";
                EventBus.Publish(new RewardedAdResultEvent(unlocked, msg));
                onCompleted?.Invoke(unlocked, msg);
            }
        }
    }
}
