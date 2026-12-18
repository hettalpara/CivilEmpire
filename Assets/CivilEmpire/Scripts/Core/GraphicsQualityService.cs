using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace CivilEmpire.Core
{
    public readonly struct GraphicsTierChangedEvent : IGameEvent
    {
        public readonly GraphicsTier Tier;
        public GraphicsTierChangedEvent(GraphicsTier tier) => Tier = tier;
    }

    /// <summary>
    /// Controls URP rendering scale, shadows, MSAA, HDR, LOD bias, and target FPS
    /// across Low, Medium, High, and Ultra presets for Android & Desktop.
    /// </summary>
    public sealed class GraphicsQualityService : MonoBehaviour
    {
        private const string PrefKey = "CE_GraphicsTier";

        public GraphicsTier CurrentTier { get; private set; } = GraphicsTier.High;

        private void Awake()
        {
            int saved = PlayerPrefs.GetInt(PrefKey, Application.isMobilePlatform ? (int)GraphicsTier.Medium : (int)GraphicsTier.High);
            ApplyTier((GraphicsTier)Mathf.Clamp(saved, 0, 3), persist: false);
        }

        public void ApplyTier(GraphicsTier tier, bool persist = true)
        {
            CurrentTier = tier;
            if (persist)
            {
                PlayerPrefs.SetInt(PrefKey, (int)tier);
                PlayerPrefs.Save();
            }

            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset
                      ?? QualitySettings.renderPipeline as UniversalRenderPipelineAsset;

            switch (tier)
            {
                case GraphicsTier.Low:
                    Application.targetFrameRate = 30;
                    QualitySettings.lodBias = 0.65f;
                    QualitySettings.maximumLODLevel = 1;
                    QualitySettings.vSyncCount = 0;
                    if (urp != null)
                    {
                        urp.renderScale = 0.68f;
                        urp.shadowDistance = 28f;
                        urp.shadowCascadeCount = 1;
                        urp.msaaSampleCount = 1;
                        urp.supportsHDR = false;
                    }
                    break;

                case GraphicsTier.Medium:
                    Application.targetFrameRate = 30;
                    QualitySettings.lodBias = 1.0f;
                    QualitySettings.maximumLODLevel = 0;
                    QualitySettings.vSyncCount = 0;
                    if (urp != null)
                    {
                        urp.renderScale = 0.85f;
                        urp.shadowDistance = 42f;
                        urp.shadowCascadeCount = 2;
                        urp.msaaSampleCount = 0;
                        urp.supportsHDR = false;
                    }
                    break;

                case GraphicsTier.High:
                    Application.targetFrameRate = 60;
                    QualitySettings.lodBias = 1.4f;
                    QualitySettings.maximumLODLevel = 0;
                    QualitySettings.vSyncCount = 0;
                    if (urp != null)
                    {
                        urp.renderScale = 1.0f;
                        urp.shadowDistance = 75f;
                        urp.shadowCascadeCount = 2;
                        urp.msaaSampleCount = 4;
                        urp.supportsHDR = true;
                    }
                    break;

                case GraphicsTier.Ultra:
                    Application.targetFrameRate = 60;
                    QualitySettings.lodBias = 2.0f;
                    QualitySettings.maximumLODLevel = 0;
                    QualitySettings.vSyncCount = 0;
                    if (urp != null)
                    {
                        urp.renderScale = 1.1f;
                        urp.shadowDistance = 110f;
                        urp.shadowCascadeCount = 4;
                        urp.msaaSampleCount = 4;
                        urp.supportsHDR = true;
                    }
                    break;
            }

            EventBus.Publish(new GraphicsTierChangedEvent(tier));
        }
    }
}
