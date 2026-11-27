Unity 6000.6.5f1 Windows build warning review, 2026-11-27.

Completed: both defects are fixed and the two surgically repaired assets are copied back into source after source-before, fixture-after and metadata SHA-256 checks. The unchanged scene snapshot builds successfully with zero errors and **1 remaining warning**, down from 56. The remaining warning is the aggregate 543-mesh pre-baked-collision compatibility notice.

The dedicated baseline reproduces the original 56 warnings: 1 TownPlots triangle-size warning, 54 duplicate-airliner-LOD warnings, and 1 aggregate pre-baked-collision compatibility warning covering 543 meshes. The build succeeds with zero errors.

`TownPlots.asset` has 19,088 vertices and 9,544 triangles; 36 triangles have an edge over 500m, with a maximum edge of 1,883.858m. The surgical repair keeps the existing mesh object and all original vertex, normal, tangent and UV0 values, subdivides only the oversized triangles, and interpolates added vertex attributes. It preserves the mesh GUID/fileID, metadata, bounds, surface shape and scene material binding. `AuroraIslandAuthoring.PlinthBox` now emits tessellated tops and skirts for future authoring runs.

The repaired mesh has 21,122 vertices and 13,072 triangles, zero triangles over 500m, and maximum edge 471.991m. Measured area is 2,193,681.784m2 before and 2,193,681.788m2 after, within floating-point tessellation roundoff. All 128 legacy-surface collision probes pass. The serialized mesh identity remains `2a2f5b9187eaf83428a0ebfd0ceb999d / 4300000`; both versions contain exactly one serialized object with fileID `4300000`.

The FBX importer already creates an LODGroup for the airliner's authored LOD names. The wrapper prefab added a second group referencing the same renderers, producing 6 groups and 27 duplicate registrations across the 3 parked aircraft. The fixture tool uses Unity's prefab API to transfer the wrapper's existing 0.50 / 0.19 / 0.035 transitions onto the imported group and remove the wrapper group. The authoring path now reuses the imported group and its review validates unique ownership. The placed-airport prefab requires no changes.

The repaired airport contains 3 groups, 27 unique renderers and zero duplicate registrations. Airliner prefab identity remains `a5149f5fd291a9e47816997c19903bd6 / 2507687835336757444` and its metadata is unchanged. The final prefab diff removes the wrapper group and adds only three transition-height overrides on the imported group, plus Unity's removal of now-unneeded stripped renderer references.

`Tools/AuroraBuildWarningsRegression.cs` is installed only in a disposable full-audit fixture. It refuses execution without batch mode and an external fixture marker, refuses existing report/output directories, validates metadata and object identities, compares surface area and bounds, preserves every existing vertex attribute, checks 128 legacy-surface collision probes, audits all parked-aircraft LOD renderers, and builds both enabled scenes as a Windows Development player. It does not save a scene or invoke the island rebuild.

Fixture: `C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FullAudit-20261127`

| Evidence | Relative fixture path |
| --- | --- |
| Baseline report | `BuildWarnings-Baseline\Report.txt` |
| Baseline Unity log | `audit-BuildWarnings-Baseline.log` |
| Surgical repair report | `BuildWarnings-Repaired\Report.txt` |
| Surgical repair Unity log | `audit-BuildWarnings-Repaired.log` |
| Repaired Windows player | `BuildWarnings-Repaired\Player\Aurora.exe` |
| Guarded copyback journal | `BuildWarnings-Copyback.json` |
| Final isolated compile, exit 0, no C# errors | `audit-BuildWarnings-FinalCompile.log` |

| Evidence | SHA-256 |
| --- | --- |
| Baseline report | `40887B3BD0C008340FE4674B6BA85F2B4B8B77DD9D7633ED8AAD147477383D76` |
| Baseline Unity log | `CFF2E21E3DECD25ECA776DDA04DFB6663AA99167CDF01B2500857C4834DC995F` |
| Surgical repair report | `D98463CA675253C6915571CF286C06CD28B63DDD58A7B263D9C74B73FB9BE7A3` |
| Surgical repair Unity log | `DA90668A2B608ED32EEFF43AF83281240E23833B78C5093875D7413C6D6C5E18` |
| Guarded copyback journal | `8C245CB7ABF2687004D93D3E13C809B043C595C2542C2CFA80D2D266F0624F61` |
| Final isolated compile log | `39B167E28D6EC2ED38E7035CC7FC0CCD6AF69EAF74E31F9425FF606AD54F7C78` |

Source and fixture repaired asset hashes match:

| Source path | Final SHA-256 |
| --- | --- |
| `Assets/05_DiaHinh/Baked/TownPlots.asset` | `52DEEAE26CDA5FFF59CCA6442EDB015E803369AF26419F90227F4826CD0997BD` |
| `Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airliner.prefab` | `CDE0E5D2C815778C44CE40CEAF656B33CA0F51E3861E2D9733956B755E29406F` |
| `Assets/02_MaNguon/DiaHinh/Editor/AuroraIslandAuthoring.cs` | `B2DE902604BCAAE8210F9691DDE922C4D2271C99849CAD58F3765223358494C9` |
| `Assets/02_MaNguon/DiaHinh/Editor/AuroraAirportAssets.cs` | `35D59C68A07E5E4BC3774829828F3D6045B74537C81BA6A8183FA6231694B267` |
| `Tools/AuroraBuildWarningsRegression.cs` | `D53B789946B5CF55E9DE0BD4B77C1D4D5790C59FC5589092E254029D8020FE34` |

The original TownPlots hash was `94CAB1423C7CA784F226CCC93D5B06C77AB46804660F54626DD4AA216045A04D`; the original airliner prefab hash was `07ABE31EED299AC07A91AB68601F1A5500D4F2FFC6F489D9E13DA1EFF99238B2`.

Unchanged files retain these SHA-256 values:

| Source path | Unchanged SHA-256 |
| --- | --- |
| `Assets/01_Canh/AuroraIsland.unity` | `03D0D650249097E63BB68D305A0151E1BC72F7E6BE8D6BBA94E06AD2D26332AD` |
| `Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airport.prefab` | `D613510DA2B063992C092BF72DBD427AC831229AE319F383558A10EC730589DA` |
| `Assets/02_MaNguon/DiaHinh/Editor/AuroraIslandRoadMesh.cs` | `193F33475F88FE7193EE6C89ABD3BDCA40FDC6F3D35BBA51E728E4141EFE5D85` |
| `Assets/05_DiaHinh/Baked/TownPlots.asset.meta` | `F6645C61FC9A10CE3A4CBF0B189A519F3C84B30419F52501B8547AE65D13C6B3` |
| `Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airliner.prefab.meta` | `1402BFC7921D129B3BEB768400BD9A2BE57F847A1565425C41316AD24588D8E6` |

The source Unity project was never launched or opened. Existing source previews, the dirty island scene, unrelated baked assets and importer metadata were not installed from the fixture. Final verification used the surgical repair tool against the source scene snapshot; it did not rebuild or save that scene.

The 543-mesh pre-baked-collision notice is a future-Unity compatibility/performance warning. No bulk importer or metadata changes are included.
