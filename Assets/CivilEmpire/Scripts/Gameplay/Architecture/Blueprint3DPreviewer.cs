using UnityEngine;

namespace CivilEmpire.Architecture
{
    /// <summary>
    /// Generates real-time 3D building previews on a LandPlot from either a legacy FloorPlanBlueprint
    /// or a full Phase 5 ArchitecturalDesignDocument.
    /// </summary>
    public sealed class Blueprint3DPreviewer : MonoBehaviour
    {
        private GameObject _previewRoot;
        private Material _holoMaterial;

        public GameObject ActivePreviewRoot => _previewRoot;

        public void ShowDesign(Transform plotRoot, ArchitecturalDesignDocument doc, bool addColliders = true)
        {
            ClearPreview();
            if (plotRoot == null || doc == null) return;
            _previewRoot = ProceduralBuildingBuilder.Build3DBuilding(doc, plotRoot, addColliders);
        }

        public void ShowPreview(Transform plotRoot, FloorPlanBlueprint bp)
        {
            ClearPreview();
            if (plotRoot == null || bp == null) return;

            EnsureMaterial();
            _previewRoot = new GameObject("Blueprint3DPreview");
            _previewRoot.transform.SetParent(plotRoot, false);
            _previewRoot.transform.localPosition = Vector3.zero;

            float cs = bp.cellSizeMeters;
            float fh = bp.floorHeightMeters;
            float halfW = (bp.gridWidth * cs) * 0.5f;
            float halfD = (bp.gridDepth * cs) * 0.5f;

            for (int f = 0; f < bp.floors; f++)
            {
                float baseY = f * fh;
                for (int z = 0; z < bp.gridDepth; z++)
                {
                    for (int x = 0; x < bp.gridWidth; x++)
                    {
                        var cell = bp.GetCell(x, z);
                        if (cell == BlueprintCellType.Empty) continue;

                        Vector3 pos = new((x + 0.5f) * cs - halfW, baseY, (z + 0.5f) * cs - halfD);
                        switch (cell)
                        {
                            case BlueprintCellType.Column:
                                SpawnPart("Col", pos + Vector3.up * (fh * 0.5f), new Vector3(0.45f, fh, 0.45f));
                                break;
                            case BlueprintCellType.Wall:
                                SpawnPart("Wall", pos + Vector3.up * (fh * 0.5f), new Vector3(cs, fh, 0.25f));
                                break;
                            case BlueprintCellType.Window:
                                SpawnPart("WinSill", pos + Vector3.up * (fh * 0.2f), new Vector3(cs, fh * 0.4f, 0.25f));
                                break;
                            case BlueprintCellType.Door:
                                SpawnPart("DoorHeader", pos + Vector3.up * (fh * 0.85f), new Vector3(cs, fh * 0.3f, 0.25f));
                                break;
                            case BlueprintCellType.RoomFloor:
                            case BlueprintCellType.Stairwell:
                                SpawnPart("Slab", pos + Vector3.up * 0.08f, new Vector3(cs, 0.16f, cs));
                                break;
                        }
                    }
                }
            }
        }

        public void ClearPreview()
        {
            if (_previewRoot != null)
            {
                Destroy(_previewRoot);
                _previewRoot = null;
            }
        }

        private void SpawnPart(string label, Vector3 localPos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = label;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_previewRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null && _holoMaterial != null) r.sharedMaterial = _holoMaterial;
        }

        private void EnsureMaterial()
        {
            if (_holoMaterial != null) return;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _holoMaterial = new Material(shader)
            {
                color = new Color(0.15f, 0.78f, 1.0f, 0.32f)
            };
            _holoMaterial.SetFloat("_Surface", 1f);
            _holoMaterial.SetFloat("_Blend", 0f);
            _holoMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _holoMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _holoMaterial.SetInt("_ZWrite", 0);
            _holoMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _holoMaterial.renderQueue = 3000;
        }
    }
}
