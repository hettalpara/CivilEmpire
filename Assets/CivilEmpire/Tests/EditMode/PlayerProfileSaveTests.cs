using CivilEmpire.Core;
using NUnit.Framework;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class PlayerProfileSaveTests
    {
        private const string TestSlot = "unit_test_player_profile";

        [TearDown]
        public void TearDown()
        {
            PlayerProfileSaveService.Delete(TestSlot);
        }

        [Test]
        public void SaveAndLoad_RoundTripsVersionedProfile_WithoutCurrency()
        {
            var data = new PlayerProfileSaveData
            {
                playerName = "Alex Mercer",
                playerXp = 340,
                cameraMode = CameraViewMode.FirstPerson.ToString(),
                sceneName = CitySceneLoader.CivilCitySceneName,
                posX = 12.5f,
                posY = 0.25f,
                posZ = -18.25f,
                yaw = 135f,
                role = PlayerRole.Worker.ToString()
            };

            Assert.IsTrue(PlayerProfileSaveService.Save(data, TestSlot));
            Assert.IsTrue(PlayerProfileSaveService.TryLoad(out var loaded, TestSlot));

            Assert.AreEqual(PlayerProfileSaveData.CurrentSchemaVersion, loaded.saveVersion);
            Assert.AreEqual("Alex Mercer", loaded.playerName);
            Assert.AreEqual(340, loaded.playerXp);
            Assert.AreEqual(3, loaded.playerLevel);
            Assert.AreEqual(CameraViewMode.FirstPerson.ToString(), loaded.cameraMode);
            Assert.AreEqual(CitySceneLoader.CivilCitySceneName, loaded.sceneName);
            Assert.AreEqual(12.5f, loaded.posX, 0.001f);
            Assert.AreEqual(0.25f, loaded.posY, 0.001f);
            Assert.AreEqual(-18.25f, loaded.posZ, 0.001f);
            Assert.AreEqual(135f, loaded.yaw, 0.01f);
            Assert.AreEqual(PlayerRole.Worker.ToString(), loaded.role);

            // Ensure serialized JSON contains no authoritative currency/ownership fields
            new LocalSaveService().TryLoadJson(TestSlot, out string rawJson);
            StringAssert.DoesNotContain("cashBalance", rawJson);
            StringAssert.DoesNotContain("ownership", rawJson);
        }

        [Test]
        public void TryLoad_HandlesCorruptedJsonAndOutOfBoundsSafely()
        {
            var rawStorage = new LocalSaveService();
            rawStorage.SaveJson(TestSlot, "{not valid json");
            Assert.IsFalse(PlayerProfileSaveService.TryLoad(out _, TestSlot));

            var bad = new PlayerProfileSaveData
            {
                playerName = "   ",
                playerXp = -500,
                posX = float.NaN,
                posY = float.PositiveInfinity,
                posZ = -9999f,
                cameraMode = "InvalidMode"
            };
            Assert.IsTrue(PlayerProfileSaveService.Save(bad, TestSlot));
            Assert.IsTrue(PlayerProfileSaveService.TryLoad(out var safe, TestSlot));
            Assert.AreEqual("Alex Mercer", safe.playerName);
            Assert.AreEqual(0, safe.playerXp);
            Assert.AreEqual(1, safe.playerLevel);
            Assert.AreEqual(CameraViewMode.ThirdPerson.ToString(), safe.cameraMode);
        }

        [Test]
        public void GetLevelProgress_ComputesLevelAndProgressBarCorrectly()
        {
            PlayerProfileSaveService.GetLevelProgress(150, out int lvl, out int into, out int needed, out float p01);
            Assert.AreEqual(2, lvl);
            Assert.AreEqual(50, into);
            Assert.AreEqual(200, needed);
            Assert.AreEqual(0.25f, p01, 0.001f);
        }
    }
}
