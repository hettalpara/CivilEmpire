using CivilEmpire.Architecture;
using CivilEmpire.Core;
using CivilEmpire.Land;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class ArchitectureDesignTests
    {
        private const string TestSlot = "unit_test_arch_designs";

        [SetUp]
        public void SetUp() => new ArchDesignSaveService().DeleteAll(TestSlot);

        [TearDown]
        public void TearDown() => new ArchDesignSaveService().DeleteAll(TestSlot);

        [Test]
        public void CadSession_DrawWallsRoomsComponentsUndoRedoAndMultiFloor_Work()
        {
            var session = new ArchCadSession();
            session.Document.floors.Clear();
            session.Document.floors.Add(new ArchFloorPlan { floorIndex = 0, label = "Ground Floor" });
            session.SetGridSettings(1.0f, true);

            // 3. Draw connected 8x6m enclosure walls
            var w1 = session.AddWall(new(-4.1f, -3.2f), new(4.2f, -2.9f), true);
            Assert.IsNotNull(w1);
            Assert.AreEqual(new Vector2(-4f, -3f), w1.start);
            Assert.AreEqual(new Vector2(4f, -3f), w1.end);
            Assert.AreEqual(8.0f, w1.LengthMeters, 0.01f);

            session.AddWall(new(4f, -3f), new(4f, 3f), true);
            session.AddWall(new(4f, 3f), new(-4f, 3f), true);
            session.AddWall(new(-4f, 3f), new(-4f, -3f), true);
            Assert.AreEqual(4, session.CurrentFloor.walls.Count);

            // 4. Add & resize rooms, prevent overlap
            var r1 = session.AddRoom(ArchRoomType.LivingRoom, new(-4f, -3f), new(4f, 6f));
            var overlap = session.AddRoom(ArchRoomType.Kitchen, new(-3f, -2f), new(3f, 3f));
            var r2 = session.AddRoom(ArchRoomType.Kitchen, new(0f, -3f), new(4f, 6f));
            Assert.IsNotNull(r1);
            Assert.IsNull(overlap, "Overlapping room must be prevented");
            Assert.IsNotNull(r2);
            Assert.AreEqual(48.0, session.Document.TotalBuiltUpAreaSqm, 0.1);

            // 5. Place doors, windows, columns & test Undo / Redo
            var entrance = session.PlaceComponent(ArchComponentKind.MainEntrance, new(-2f, -2.9f));
            var win = session.PlaceComponent(ArchComponentKind.Window, new(2f, 3f));
            Assert.IsNotNull(entrance);
            Assert.IsNotNull(win);
            int preUndoFx = session.CurrentFloor.fixtures.Count;
            Assert.IsTrue(session.Undo());
            Assert.AreEqual(preUndoFx - 1, session.CurrentFloor.fixtures.Count);
            Assert.IsTrue(session.Redo());
            Assert.AreEqual(preUndoFx, session.CurrentFloor.fixtures.Count);

            // 6. Add upper floor cleanly
            Assert.IsTrue(session.AddUpperFloor(3, out _));
            Assert.AreEqual(2, session.Document.FloorCount);
        }

        [Test]
        public void Validation_ChecksBoundariesOverlapsDisconnectedWallsFarAndUse()
        {
            var go = new GameObject("TempPlot");
            var plot = go.AddComponent<LandPlot>();
            plot.ConfigureDetailed("PLOT-RES-99", "Unit Test Plot", "Oakwood", ZoneType.Residential,
                new Vector2(20f, 20f), 3, 40000, 40000, PlotOwnershipStatus.Owned, "local-player", "Tester",
                "Ave", "Max 3F", null);

            var session = new ArchCadSession(ArchCadSession.CreateStarterForPlot(plot));
            var validReport = ArchitecturalValidationService.Validate(session.Document, plot, "local-player");
            Assert.IsTrue(validReport.IsValid, validReport.BuildSummaryText());

            // Boundary violation
            var outWall = session.AddWall(new(-15f, 0f), new(-12f, 0f), true);
            Assert.IsFalse(ArchitecturalValidationService.Validate(session.Document, plot, "local-player").IsValid);
            session.SelectedItemId = outWall.id;
            session.DeleteSelected();

            // Disconnected wall inside boundary
            var discWall = session.AddWall(new(-2f, -1f), new(-2f, 1f), false);
            var discReport = ArchitecturalValidationService.Validate(session.Document, plot, "local-player");
            Assert.IsFalse(discReport.IsValid);
            Assert.IsTrue(discReport.BuildSummaryText().Contains("disconnected"));
            session.SelectedItemId = discWall.id;
            session.DeleteSelected();

            // Wrong building use
            session.Document.buildingType = ZoneType.Industrial;
            Assert.IsFalse(ArchitecturalValidationService.Validate(session.Document, plot, "local-player").IsValid);
            session.Document.buildingType = ZoneType.Residential;

            // Unowned plot check
            Assert.IsFalse(ArchitecturalValidationService.Validate(session.Document, plot, "other-player").IsValid);

            Object.DestroyImmediate(go);
        }

        [Test]
        public void SaveService_RoundTripsRenamesDuplicatesAndDeletes()
        {
            var svc = new ArchDesignSaveService();
            var doc = ArchCadSession.CreateStarterForPlot(null);
            doc.buildingName = "Phase5 Villa";
            doc.materials.wallMaterial = ArchMaterialPreset.Stone;
            doc.materials.roofMaterial = ArchMaterialPreset.Metal;

            Assert.IsTrue(svc.SaveDesign(doc, TestSlot));
            Assert.IsTrue(svc.TryLoadDesign(doc.buildingId, out var loaded, TestSlot));
            Assert.AreEqual("Phase5 Villa", loaded.buildingName);
            Assert.AreEqual(ArchMaterialPreset.Stone, loaded.materials.wallMaterial);

            Assert.IsTrue(svc.RenameDesign(doc.buildingId, "Phase5 Manor", TestSlot));
            Assert.IsTrue(svc.TryLoadDesign(doc.buildingId, out loaded, TestSlot));
            Assert.AreEqual("Phase5 Manor", loaded.buildingName);

            var dup = svc.DuplicateDesign(doc.buildingId, TestSlot);
            Assert.IsNotNull(dup);
            Assert.AreNotEqual(doc.buildingId, dup.buildingId);
            Assert.AreEqual(2, svc.LoadCatalog(TestSlot).designs.Count);

            Assert.IsTrue(svc.DeleteDesign(dup.buildingId, TestSlot));
            Assert.AreEqual(1, svc.LoadCatalog(TestSlot).designs.Count);
        }
    }
}
