using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.World
{
    public interface IInteractable : IWorldInteractable
    {
    }

    public readonly struct WeatherChangedEvent : IGameEvent
    {
        public readonly WeatherType Weather;
        public readonly float TimeOfDayHours;
        public WeatherChangedEvent(WeatherType weather, float timeOfDayHours)
        {
            Weather = weather;
            TimeOfDayHours = timeOfDayHours;
        }
    }

    [Serializable]
    public sealed class DistrictInfo
    {
        public ZoneType zone;
        public string displayName;
        public Vector3 center;
        public Vector2 size;
        public int maxAllowedFloors;
        public float baseLandPricePerSqm;
    }

    /// <summary>
    /// Controls open-world city districts, day/night cycle, dynamic URP weather (Clear/Overcast/Rain/Foggy),
    /// and world landmarks.
    /// </summary>
    public sealed class CityWorldManager : MonoBehaviour
    {
        [Header("Environment")]
        [SerializeField] private Light sunLight;
        [SerializeField] private ParticleSystem rainParticles;
        [SerializeField, Range(0f, 24f)] private float timeOfDayHours = 10.5f;
        [SerializeField] private float dayCycleMinutes = 12f;
        [SerializeField] private bool advanceTimeAutomatically = true;
        [SerializeField] private WeatherType currentWeather = WeatherType.Clear;

        [Header("Districts")]
        [SerializeField] private List<DistrictInfo> districts = new();

        private float _weatherTimer;
        private const float WeatherCycleSeconds = 120f;

        public WeatherType CurrentWeather => currentWeather;
        public float TimeOfDayHours => timeOfDayHours;
        public IReadOnlyList<DistrictInfo> Districts => districts;

        private void Awake()
        {
            if (sunLight == null)
            {
                sunLight = RenderSettings.sun;
            }
            if (districts.Count == 0)
            {
                SeedDefaultDistricts();
            }
            ApplyEnvironmentVisuals();
        }

        private void Update()
        {
            if (advanceTimeAutomatically)
            {
                float hoursPerSecond = 24f / Mathf.Max(60f, dayCycleMinutes * 60f);
                timeOfDayHours = (timeOfDayHours + Time.deltaTime * hoursPerSecond) % 24f;
            }

            _weatherTimer += Time.deltaTime;
            if (_weatherTimer >= WeatherCycleSeconds)
            {
                _weatherTimer = 0f;
                int next = ((int)currentWeather + 1) % Enum.GetValues(typeof(WeatherType)).Length;
                SetWeather((WeatherType)next);
            }

            UpdateSunTransform();
        }

        public void SetWeather(WeatherType weather)
        {
            currentWeather = weather;
            ApplyEnvironmentVisuals();
            EventBus.Publish(new WeatherChangedEvent(currentWeather, timeOfDayHours));
        }

        public void SetTimeOfDay(float hours)
        {
            timeOfDayHours = Mathf.Repeat(hours, 24f);
            UpdateSunTransform();
            ApplyEnvironmentVisuals();
            EventBus.Publish(new WeatherChangedEvent(currentWeather, timeOfDayHours));
        }

        public DistrictInfo GetDistrict(ZoneType zone)
        {
            for (int i = 0; i < districts.Count; i++)
            {
                if (districts[i].zone == zone) return districts[i];
            }
            return districts.Count > 0 ? districts[0] : null;
        }

        private void UpdateSunTransform()
        {
            if (sunLight == null) return;
            float normalizedDay = timeOfDayHours / 24f;
            float pitch = (normalizedDay * 360f) - 90f;
            sunLight.transform.rotation = Quaternion.Euler(pitch, 145f, 0f);

            float dayFactor = Mathf.Clamp01(Mathf.Sin(normalizedDay * Mathf.PI));
            float weatherDim = currentWeather switch
            {
                WeatherType.Clear => 1.0f,
                WeatherType.Overcast => 0.65f,
                WeatherType.Rain => 0.45f,
                WeatherType.Foggy => 0.55f,
                _ => 1f
            };
            sunLight.intensity = Mathf.Lerp(0.15f, 1.35f, dayFactor) * weatherDim;
            sunLight.color = Color.Lerp(new Color(1f, 0.58f, 0.36f), new Color(1f, 0.97f, 0.92f), dayFactor);
        }

        private void ApplyEnvironmentVisuals()
        {
            RenderSettings.fog = true;
            switch (currentWeather)
            {
                case WeatherType.Clear:
                    RenderSettings.fogDensity = 0.0022f;
                    RenderSettings.fogColor = new Color(0.68f, 0.80f, 0.92f);
                    if (rainParticles != null && rainParticles.isPlaying) rainParticles.Stop();
                    break;
                case WeatherType.Overcast:
                    RenderSettings.fogDensity = 0.0045f;
                    RenderSettings.fogColor = new Color(0.56f, 0.60f, 0.65f);
                    if (rainParticles != null && rainParticles.isPlaying) rainParticles.Stop();
                    break;
                case WeatherType.Rain:
                    RenderSettings.fogDensity = 0.0075f;
                    RenderSettings.fogColor = new Color(0.42f, 0.48f, 0.54f);
                    if (rainParticles != null && !rainParticles.isPlaying) rainParticles.Play();
                    break;
                case WeatherType.Foggy:
                    RenderSettings.fogDensity = 0.014f;
                    RenderSettings.fogColor = new Color(0.72f, 0.75f, 0.78f);
                    if (rainParticles != null && rainParticles.isPlaying) rainParticles.Stop();
                    break;
            }
        }

        private void SeedDefaultDistricts()
        {
            districts = new List<DistrictInfo>
            {
                new()
                {
                    zone = ZoneType.Residential,
                    displayName = "Oakwood Residential District",
                    center = new Vector3(-55f, 0f, 40f),
                    size = new Vector2(90f, 90f),
                    maxAllowedFloors = 4,
                    baseLandPricePerSqm = 110f
                },
                new()
                {
                    zone = ZoneType.Commercial,
                    displayName = "Metro Commercial Plaza",
                    center = new Vector3(55f, 0f, 40f),
                    size = new Vector2(90f, 90f),
                    maxAllowedFloors = 10,
                    baseLandPricePerSqm = 210f
                },
                new()
                {
                    zone = ZoneType.Industrial,
                    displayName = "Ironworks Industrial Park",
                    center = new Vector3(0f, 0f, -55f),
                    size = new Vector2(140f, 80f),
                    maxAllowedFloors = 3,
                    baseLandPricePerSqm = 85f
                },
                new()
                {
                    zone = ZoneType.Agricultural,
                    displayName = "Greenbelt Agricultural Belt",
                    center = new Vector3(-80f, 0f, -38f),
                    size = new Vector2(60f, 70f),
                    maxAllowedFloors = 2,
                    baseLandPricePerSqm = 55f
                },
                new()
                {
                    zone = ZoneType.MixedUse,
                    displayName = "Crosstown Mixed-Use Corridor",
                    center = new Vector3(0f, 0f, 52f),
                    size = new Vector2(70f, 50f),
                    maxAllowedFloors = 6,
                    baseLandPricePerSqm = 155f
                }
            };
        }
    }
}
