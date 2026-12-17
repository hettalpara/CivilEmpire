using System.Collections;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.UI;
using CivilEmpire.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace CivilEmpire.Tests.PlayMode
{
    public sealed class ArchitectureEditorTests
    {
        private const string TestArchSlot = "test_phase5_arch_designs";
        private const string TestLandSlot = "test_phase5_land_registry";

        [UnityTest]
        public IEnumerator ArchitectureStudio_OwnershipGate2DTo3DMaterialsValidationSaveAndSubmit_Work()
        {
            var landCleaner = new LandRegistrySaveService();
            var archCleaner = new ArchDesignSaveService();
            landCleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            landCleaner.Delete(TestLandSlot);
            archCleaner.DeleteAll(TestArchSlot);

            yield return SceneManager.LoadSceneAsync(CitySceneLoader.CivilCitySceneName, LoadSceneMode.Single);
            yield return null;

            var land = Object.FindAnyObjectByType<LandManager>();
            var economy = Object.FindAnyObjectByType<PlayerEconomyManager>();
            var permits = Object.FindAnyObjectByType<PermitInspectionManager>();
            var studio = Object.FindAnyObjectByType<ArchitectureEditorStudio>();

            Assert.IsNotNull(land);
            Assert.IsNotNull(economy);
            Assert.IsNotNull(permits);
            Assert.IsNotNull(studio);

            land.ConfigureSaveSlotForTests(TestLandSlot, false);
            studio.ConfigureSaveSlotForTests(TestArchSlot);
            economy.ResetForMode(GameModeType.Career);

            var availPlot = land.GetPlotById("PLOT-RES-01");
            var rivalPlot = land.GetPlotById("PLOT-AGR-02");
            Assert.IsNotNull(availPlot);
            Assert.IsNotNull(rivalPlot);

            // 2. Attempt to open Architecture Editor on unowned & rival plots -> blocked!
            Assert.IsFalse(studio.TryOpenForPlot(availPlot, out _), "Must block editor on unowned plot");
            Assert.IsTrue(studio.LastOpenBlockedByOwnership);
            Assert.IsFalse(studio.IsOpen);
            Assert.IsFalse(studio.TryOpenForPlot(rivalPlot, out _), "Must block editor on rival's plot");
            Assert.IsTrue(studio.LastOpenBlockedByOwnership);

            // Purchase plot first, then open Architecture Studio cleanly
            Assert.IsTrue(land.TryPurchasePlot(availPlot, land.LocalPlayerId, "Alex Mercer", "idem-arch-01").Success);
            Assert.IsTrue(studio.TryOpenForPlot(availPlot, out string openMsg), openMsg);
            Assert.IsTrue(studio.IsOpen);
            yield return null;

            // 3, 4, 5, 6. Edit 2D plan, add room & components, add floor, customize materials
            var session = studio.Session;
            session.Document.buildingName = "Oakwood Custom Estate";
            int baseWallCount = session.CurrentFloor.walls.Count;
            var partWall = session.AddWall(new(0f, -3f), new(0f, 3f), false);
            Assert.IsNotNull(partWall);
            Assert.AreEqual(baseWallCount + 1, session.CurrentFloor.walls.Count);

            var balcony = session.PlaceComponent(ArchComponentKind.Balcony, new(0f, -5.8f));
            Assert.IsNotNull(balcony);

            // Verify Undo/Redo
            Assert.IsTrue(session.Undo());
            Assert.IsTrue(session.Redo());

            // 9. Change PBR materials & tint
            session.SetMaterials(ArchMaterialPreset.Stone, ArchMaterialPreset.Wood, ArchMaterialPreset.Metal,
                ArchMaterialPreset.Wood, ArchMaterialPreset.Glass, "#D47255");

            // 7 & 8. Switch to 3D Preview & project 3D building onto plot
            studio.SwitchMode(ArchEditorMode.Preview3D);
            yield return null;
            var stageBuilding = GameObject.Find($"Building3D_{session.Document.buildingId}");
            Assert.IsNotNull(stageBuilding, "3D Building mesh should generate in Preview3D mode");
            Assert.Greater(stageBuilding.GetComponentsInChildren<Renderer>().Length, 4);

            studio.ProjectCurrentDesignOntoPlot();
            var previewer = availPlot.GetComponent<Blueprint3DPreviewer>();
            Assert.IsNotNull(previewer);
            Assert.IsNotNull(previewer.ActivePreviewRoot, "Projected 3D building must exist on plot");
            Assert.Greater(previewer.ActivePreviewRoot.GetComponentsInChildren<Collider>().Length, 4,
                "3D plot building should include colliders");

            // 11. Unapproved design cannot be used for construction permit handoff
            Assert.IsFalse(permits.TryApproveApprovedDesign(availPlot, session.Document, out _),
                "Draft design must NOT be eligible for construction approval");

            // 10 & 12. Validate, save, reload & submit valid design for approval
            Assert.IsTrue(session.TrySubmitForApproval(availPlot, land.LocalPlayerId, out var report, out string submitMsg), submitMsg);
            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(ArchDesignStatus.Approved, session.Document.status);

            var svc = new ArchDesignSaveService();
            Assert.IsTrue(svc.SaveDesign(session.Document, TestArchSlot));
            Assert.IsTrue(svc.TryLoadDesign(session.Document.buildingId, out var reloaded, TestArchSlot));
            Assert.AreEqual(ArchDesignStatus.Approved, reloaded.status);
            Assert.AreEqual(ArchMaterialPreset.Stone, reloaded.materials.wallMaterial);

            Assert.IsTrue(permits.TryApproveApprovedDesign(availPlot, reloaded, out string permitMsg), permitMsg);

            studio.Close();
            yield return null;
            Assert.IsFalse(studio.IsOpen);

            landCleaner.Delete(LandRegistrySaveService.DefaultSlotName);
            landCleaner.Delete(TestLandSlot);
            archCleaner.DeleteAll(TestArchSlot);
        }
    }
}
