using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.Vehicle
{
    /// <summary>
    /// Render-only coachwork, in metres, for the existing 1.95 x 4.5 m Roadster.
    /// The imported shell, door partition, chassis and controller keep ownership of
    /// their geometry/physics. Small details are combined by finish, not colliders.
    /// Displays are actual emissive mesh glyphs and mechanical needles (no Canvas).
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(300)]
    public sealed class RoadsterCabinDetail : MonoBehaviour
    {
        public const string DetailRootName = "Aurora_Cabin_Detail_V1";
        private static readonly Vector3 DoorHinge = new Vector3(-.90f, .55f, .78f);
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly int[] DigitMasks = { 0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f };
        private static Texture2D carbonAlbedo, carbonNormal, leatherNormal, brushedNormal;
        private static Texture2D frontLensAlbedo, frontLensEmission, rearLensAlbedo, rearLensEmission, lensNormal;
        private static Material sharedTubCarbon;
        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly Mesh[] digits = new Mesh[10];
        private readonly Mesh[] gearGlyphs = new Mesh[4];
        private readonly MeshFilter[] speedDigits = new MeshFilter[3];
        private RoadsterColorCustomizer appearance;
        private Transform vehicleRoot, detailRoot, driverDoorcard, doorVisualHinge;
        private Transform passengerDoorcard,passengerVisualHinge;
        private Transform rearBench, twoSeatBulkhead;
        private Material upholstery, softTrim;
        private Transform speedNeedle, pressureNeedle, pressureBar, conditionBar;
        private Transform brakePedal, acceleratorPedal, selector, selectorGrip;
        private Transform leftIndicator, rightIndicator, headlightIndicator;
        private Transform steeringYoke;
        private Transform roadsterYoke, utilityWheel, roadsterDashMark;
        private MeshFilter gearDisplay;
        private Renderer paintSwatch;
        private MeshRenderer headlightIndicatorRenderer;
        private Material accent, ambient, headlightLowMat, headlightHighMat;
        private MaterialPropertyBlock swatchProperties;
        private Color lastAmbientEmission;
        private bool hasLastAmbientEmission;
        private readonly Mesh[] modelBadges = new Mesh[AuroraPlayerCars.All.Length];
        private MeshFilter modelBadge;
        private float nextHingeLookup;
        private float smoothedSteer;
        private float maxSpeedDialKmh = 360f;
        private float liveBrakePressure;
        private int lastSpeedDisplayed = -1;
        private int lastGearIndex = -1;
        private bool built;

        public Transform DriverDoorcard => driverDoorcard;
        public Transform SteeringYoke => steeringYoke;
        internal Vector3 SelectorGrip => selectorGrip.position;

        internal Vector3 GetPedalContact(bool braking) =>
            (braking ? brakePedal : acceleratorPedal).TransformPoint(new Vector3(0f, -.012f, -.016f));

        internal void SetSelectorTravel(float travel)
        {
            if (selector != null) selector.localRotation = Quaternion.Euler(travel * 25f, 0f, 0f);
        }

        public static RoadsterCabinDetail EnsureDetails(Transform root)
        {
            if (root == null) return null;
            Transform cockpit = root.Find("Tesla_Cockpit_Interior");
            if (cockpit == null) return null;
            var detail = cockpit.GetComponent<RoadsterCabinDetail>();
            if (detail == null) detail = cockpit.gameObject.AddComponent<RoadsterCabinDetail>();
            detail.Initialize(root);
            RoadsterDriverAvatar.Ensure(root);
            return detail;
        }

        public void Initialize(Transform root)
        {
            vehicleRoot = root;
            if (appearance == null) appearance = root.GetComponent<RoadsterColorCustomizer>();
            if (built && detailRoot != null) return;
            built = true;
            DisableLegacyTrim();
            Transform tub = transform.Find(RoadsterQuickSetup.MONOCOQUE_CHASSIS_NAME);
            if (tub != null && tub.TryGetComponent(out MeshRenderer tubRenderer))
                tubRenderer.sharedMaterial = GetCarbonMaterial();
            Transform previous = transform.Find(DetailRootName);
            if (previous != null)
            {
                previous.name += "_Obsolete";
                previous.gameObject.SetActive(false);
                RoadsterQuickSetup.SafeDestroy(previous.gameObject);
            }
            detailRoot = NewRoot(transform, DetailRootName);
            BuildCabin();
            ApplyCustomization(appearance);
            SetParkedInstruments();
        }

        private void DisableLegacyTrim()
        {
            foreach (string name in new[] { "Dashboard_Main", "Screen_17Inch", "Driver_SeatBase", "Driver_SeatBack",
                "Passenger_SeatBase", "Passenger_SeatBack", "Rear_SeatBase", "Rear_SeatBack", "Center_Console",
                "Undertray_Subfloor_Plate", "A_Pillar_Left", "A_Pillar_Right", "Rearview_Mirror",
                "Wing_Mirror_Left", "Wing_Mirror_Right", "Tesla_Gear_Shifter" })
            {
                Transform old = transform.Find(name);
                if (old != null) old.gameObject.SetActive(false);
            }
            Transform fill = transform.Find("Cabin_Interior_FillLight");
            if (fill != null && fill.TryGetComponent(out Light light))
            {
                light.intensity = .30f;
                light.range = 1.45f;
                light.shadows = LightShadows.None;
            }
        }

        private void BuildCabin()
        {
            Material leather = upholstery = Finish("Cabin upholstery", new Color(.063f, .071f, .082f), .015f, .31f);
            SetNormal(leather, GetLeatherNormal(), .30f, new Vector2(12f, 12f));
            Material suede = softTrim = Finish("Cabin soft trim", new Color(.031f, .037f, .044f), 0f, .16f);
            SetNormal(suede, GetLeatherNormal(), .20f, new Vector2(18f, 18f));
            Material carbon = Finish("Satin Twill Carbon", Color.white, .27f, .56f);
            ConfigureCarbonMaterial(carbon);
            Material alloy = Finish("Satin Machined Titanium", new Color(.49f, .54f, .60f), .91f, .66f);
            SetNormal(alloy, GetBrushedNormal(), .18f, new Vector2(2f, 2f));
            Material black = Finish("Recesses · Rubber", new Color(.010f, .014f, .019f), .04f, .24f);
            Material glass = Finish("Instrument Optical Glass", new Color(.014f, .026f, .039f), .20f, .85f);
            Material ivory = Finish("Ceramic Instrument Markings", new Color(.78f, .85f, .89f), .08f, .42f, .42f);
            Material cyan = Finish("Ice Phosphor", new Color(.18f, .76f, .90f), .06f, .5f, 1.2f);
            Material red = Finish("Safety Vermilion", new Color(.72f, .045f, .035f), .12f, .5f, .15f);
            accent = Finish("Bespoke Stitching", new Color(.55f, .30f, .21f), .03f, .30f);
            ambient = Finish("Indirect Ambient Light Guide", new Color(.12f, .45f, .61f), 0f, .48f, .75f);
            headlightLowMat = Finish("Low Beam Indicator Green", new Color(.14f, .86f, .44f), .06f, .5f, 1.35f);
            headlightHighMat = Finish("High Beam Indicator Blue", new Color(.16f, .62f, 1.0f), .06f, .5f, 1.65f);
            var trim = new Batch();
            BuildDashboard(trim, leather, suede, carbon, alloy, black, ivory);
            BuildSeat(trim, -.36f, leather, suede, carbon, alloy, black, red);
            BuildSeat(trim, .36f, leather, suede, carbon, alloy, black, red);
            BuildConsole(trim, leather, carbon, alloy, black, ivory);
            BuildGearSelector(carbon, alloy, leather, ivory);
            BuildFootwell(trim, suede, alloy, black);
            trim.Commit(this, detailRoot, "Coachwork · Stitched Nappa / Twill / Titanium", true);

            twoSeatBulkhead = NewRoot(detailRoot, "Two-seat cabin bulkhead");
            var partition = new Batch();
            partition.RoundedBox(leather, new Vector3(0f, .51f, -.57f), new Vector3(1.38f, .42f, .065f), .025f);
            partition.Commit(this, twoSeatBulkhead, "Cabin partition", true);
            BuildRearBench(leather, suede, carbon, alloy, red);

            var passenger = new Batch();
            BuildDoorcard(passenger, 1f, leather, suede, carbon, alloy, black, ivory);
            passengerDoorcard=NewRoot(detailRoot,"Passenger Doorcard · Follows Native Door");
            passenger.Commit(this, passengerDoorcard, "Passenger Doorcard", true);
            driverDoorcard = NewRoot(detailRoot, "Driver Doorcard · Follows Native Door");
            var driver = new Batch();
            BuildDoorcard(driver, -1f, leather, suede, carbon, alloy, black, ivory);
            driver.Commit(this, driverDoorcard, "Driver Doorcard Trim", true);
            BuildYoke(leather, carbon, alloy, black, ivory);
            BuildInstruments(glass, alloy, black, ivory, cyan, red);
            BuildPedalMotion(alloy, black);
        }

        private void BuildRearBench(Material leather, Material fabric, Material trim, Material alloy, Material red)
        {
            rearBench = NewRoot(detailRoot, "Jeep rear bench and cargo partition");
            var bench = new Batch();
            bench.RoundedBox(trim, new Vector3(0f, .335f, -1.02f), new Vector3(1.37f, .13f, .46f), .045f);
            bench.RoundedBox(fabric, new Vector3(0f, .255f, -.74f), new Vector3(1.38f, .056f, .34f), .025f);
            bench.RoundedBox(trim, new Vector3(0f, .48f, -1.286f), new Vector3(1.37f, .44f, .063f), .025f);
            foreach (float x in new[] { -.36f, .36f })
            {
                bench.RoundedBox(leather, new Vector3(x, .41f, -1.01f), new Vector3(.63f, .12f, .43f), .05f);
                bench.RoundedBox(fabric, new Vector3(x, .474f, -.99f), new Vector3(.46f, .020f, .32f), .018f);
                bench.RoundedBox(leather, new Vector3(x, .629f, -1.228f), new Vector3(.62f, .36f, .106f), .045f);
                bench.RoundedBox(fabric, new Vector3(x, .648f, -1.171f), new Vector3(.44f, .26f, .023f), .02f);
                bench.RoundedBox(leather, new Vector3(x, .862f, -1.232f), new Vector3(.255f, .141f, .119f), .039f);
                bench.RoundedBox(red, new Vector3(x * .32f, .484f, -1.12f), new Vector3(.043f, .061f, .048f), .009f);
                bench.Line(alloy, new Vector3(x, .77f, -1.212f), new Vector3(x, .817f, -1.212f), .012f);
                Stitch(bench, new Vector3(x - .24f, .717f, -1.156f), new Vector3(x + .24f, .717f, -1.156f), .014f);
            }
            bench.Commit(this, rearBench, "Two trimmed rear seats and footwell", true);
        }

        private void BuildDashboard(Batch b, Material leather, Material suede, Material carbon,
            Material alloy, Material black, Material ivory)
        {
            // Swept, undercut crash pad. The upper surface rolls into the fascia;
            // there is no full-width rectangular cube in the windshield sightline.
            var section = new[] { new Vector2(.605f, .76f), new Vector2(.625f, .52f),
                new Vector2(.685f, .475f), new Vector2(.742f, .52f), new Vector2(.775f, .66f),
                new Vector2(.755f, .82f), new Vector2(.69f, .865f), new Vector2(.62f, .83f) };
            b.Dashboard(leather, section);
            for (int i = 0; i < 24; i++)
            {
                float x0 = Mathf.Lerp(-.695f, .695f, i / 24f);
                float x1 = Mathf.Lerp(-.695f, .695f, (i + 1f) / 24f);
                float y0 = .675f + .016f * Mathf.Cos(x0 * 3f);
                float y1 = .675f + .016f * Mathf.Cos(x1 * 3f);
                b.Line(alloy, new Vector3(x0, y0, .475f), new Vector3(x1, y1, .475f), .0032f);
                b.Line(ambient, new Vector3(x0, y0 + .008f, .48f), new Vector3(x1, y1 + .008f, .48f), .0015f);
            }
            b.RoundedBox(suede, new Vector3(.375f, .644f, .492f), new Vector3(.47f, .065f, .019f), .012f);
            Stitch(b, new Vector3(.15f, .746f, .528f), new Vector3(.66f, .746f, .538f), .007f);
            roadsterDashMark = NewRoot(detailRoot, "Roadster Dashboard Mark");
            var dashMark = new Geometry();
            dashMark.Label("ROADSTER", new Vector3(.47f, .645f, .479f), .008f);
            AddMesh(roadsterDashMark, Own(dashMark.ToMesh("Roadster Dashboard Mark")), ivory);
            foreach (float x in new[] { -.625f, -.075f, .27f, .63f })
            {
                b.RoundedBox(alloy, new Vector3(x, .718f, .488f), new Vector3(.125f, .041f, .025f), .012f);
                b.RoundedBox(black, new Vector3(x, .718f, .471f), new Vector3(.111f, .027f, .012f), .009f);
                for (int v = 0; v < 4; v++)
                    b.RoundedBox(alloy, new Vector3(x - .041f + v * .027f, .718f, .462f), new Vector3(.003f, .021f, .005f), .001f);
                b.RoundedBox(leather, new Vector3(x + .01f, .718f, .458f), new Vector3(.022f, .008f, .008f), .002f);
            }
            b.RoundedBox(carbon, new Vector3(-.36f, .565f, .585f), new Vector3(.34f, .072f, .19f), .026f);
            b.RoundedBox(leather, new Vector3(-.13f, .43f, .43f), new Vector3(.055f, .21f, .25f), .025f);
            b.RoundedBox(leather, new Vector3(.13f, .43f, .43f), new Vector3(.055f, .21f, .25f), .025f);
            // Defroster slots stay behind the gauges, recessed into the crash pad.
            for (int i = 0; i < 17; i++)
                b.RoundedBox(black, new Vector3(-.56f + i * .07f, .765f, .724f), new Vector3(.037f, .003f, .015f), .001f);
        }

        private void BuildSeat(Batch b, float x, Material leather, Material suede, Material carbon,
            Material alloy, Material black, Material red)
        {
            Quaternion recline = Quaternion.Euler(-14f, 0f, 0f);
            b.RoundedBox(carbon, new Vector3(x, .32f, -.015f), new Vector3(.44f, .10f, .47f), .044f);
            b.RoundedBox(leather, new Vector3(x, .386f, .045f), new Vector3(.41f, .095f, .435f), .042f);
            b.RoundedBox(suede, new Vector3(x, .435f, .055f), new Vector3(.265f, .018f, .35f), .008f);
            foreach (float side in new[] { -1f, 1f })
            {
                b.RoundedBox(leather, new Vector3(x + side * .178f, .439f, .02f), new Vector3(.070f, .11f, .42f), .034f,
                    Quaternion.Euler(0f, 0f, side * -12f));
                b.RoundedBox(alloy, new Vector3(x + side * .16f, .281f, .015f), new Vector3(.027f, .023f, .40f), .009f);
                Stitch(b, new Vector3(x + side * .139f, .45f, -.115f), new Vector3(x + side * .139f, .45f, .215f), .009f);
            }
            b.RoundedBox(carbon, new Vector3(x, .729f, -.24f), new Vector3(.433f, .59f, .115f), .047f, recline);
            b.RoundedBox(leather, new Vector3(x, .741f, -.181f), new Vector3(.391f, .543f, .075f), .034f, recline);
            b.RoundedBox(suede, new Vector3(x, .733f, -.135f), new Vector3(.255f, .408f, .037f), .017f, recline);
            for (int i = 0; i < 7; i++)
            {
                float y = .565f + i * .043f;
                float z = -.13f - (y - .73f) * .249f;
                b.RoundedBox(leather, new Vector3(x, y, z), new Vector3(.248f, .009f, .009f), .004f, recline);
            }
            foreach (float side in new[] { -1f, 1f })
            {
                b.RoundedBox(leather, new Vector3(x + side * .173f, .724f, -.126f), new Vector3(.072f, .35f, .10f), .032f,
                    recline * Quaternion.Euler(0f, side * -17f, side * -8f));
                b.RoundedBox(carbon, new Vector3(x + side * .071f, .934f, -.22f), new Vector3(.077f, .041f, .023f), .012f, recline);
                b.RoundedBox(black, new Vector3(x + side * .071f, .934f, -.205f), new Vector3(.057f, .023f, .015f), .010f, recline);
                Stitch(b, new Vector3(x + side * .137f, .54f, -.074f), new Vector3(x + side * .137f, .89f, -.162f), .009f);
            }
            b.RoundedBox(carbon, new Vector3(x, 1.024f, -.322f), new Vector3(.274f, .16f, .102f), .046f, recline);
            b.RoundedBox(leather, new Vector3(x, 1.028f, -.27f), new Vector3(.244f, .13f, .035f), .017f, recline);
            Stitch(b, new Vector3(x - .095f, 1.075f, -.268f), new Vector3(x + .095f, 1.075f, -.268f), .008f);
            float inward = x < 0f ? 1f : -1f;
            b.RoundedBox(black, new Vector3(x + inward * .236f, .456f, -.035f), new Vector3(.031f, .073f, .048f), .010f,
                Quaternion.Euler(0f, 0f, inward * -15f));
            b.RoundedBox(red, new Vector3(x + inward * .236f, .493f, -.035f), new Vector3(.024f, .009f, .036f), .003f);
            // Parked shoulder belt is routed beside the bolster, not through the driver.
            b.Line(black, new Vector3(x - inward * .22f, .96f, -.29f), new Vector3(x - inward * .225f, .43f, -.11f), .011f);
        }

        private void BuildConsole(Batch b, Material leather, Material carbon, Material alloy, Material black, Material ivory)
        {
            b.RoundedBox(carbon, new Vector3(0f, .403f, .10f), new Vector3(.215f, .19f, .83f), .047f);
            b.RoundedBox(alloy, new Vector3(0f, .503f, .155f), new Vector3(.18f, .012f, .61f), .005f);
            b.RoundedBox(black, new Vector3(0f, .512f, .155f), new Vector3(.168f, .013f, .59f), .006f);
            b.RoundedBox(leather, new Vector3(0f, .512f, -.233f), new Vector3(.192f, .071f, .21f), .032f);
            Stitch(b, new Vector3(-.073f, .548f, -.31f), new Vector3(-.073f, .548f, -.154f), .007f);
            Stitch(b, new Vector3(.073f, .548f, -.31f), new Vector3(.073f, .548f, -.154f), .007f);
            // Deep cup well with an open machined retaining ring, not a solid cap.
            b.Disc(black, new Vector3(0f, .522f, -.061f), .056f, Vector3.up);
            b.Ring(alloy, new Vector3(0f, .524f, -.061f), .052f, .057f, Vector3.up);
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                b.RoundedBox(black, new Vector3(Mathf.Cos(a) * .045f, .527f, -.061f + Mathf.Sin(a) * .045f),
                    new Vector3(.018f, .012f, .009f), .004f, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f));
            }
            foreach (float x in new[] { -.048f, .048f })
            {
                b.Ring(alloy, new Vector3(x, .534f, .115f), .020f, .026f, Vector3.up);
                b.Disc(black, new Vector3(x, .536f, .115f), .021f, Vector3.up);
                for (int n = 0; n < 20; n++)
                {
                    float a = n * Mathf.PI / 10f;
                    b.Line(alloy, new Vector3(x + Mathf.Cos(a) * .024f, .527f, .115f + Mathf.Sin(a) * .024f),
                        new Vector3(x + Mathf.Cos(a) * .024f, .536f, .115f + Mathf.Sin(a) * .024f), .0007f);
                }
                b.RoundedBox(ivory, new Vector3(x, .539f, .128f), new Vector3(.002f, .002f, .007f), .0007f);
            }
            for (int i = 0; i < 3; i++)
            {
                float x = -.054f + i * .054f;
                b.RoundedBox(alloy, new Vector3(x, .531f, .208f), new Vector3(.039f, .016f, .041f), .006f);
                b.RoundedBox(black, new Vector3(x, .541f, .208f), new Vector3(.032f, .010f, .032f), .004f);
                b.Line(i == 1 ? ambient : ivory, new Vector3(x - .007f, .547f, .208f), new Vector3(x + .007f, .547f, .208f), .001f);
            }
        }

        private void BuildGearSelector(Material carbon, Material alloy, Material leather, Material ivory)
        {
            var basePlate = new Batch();
            Vector3 pivot = new Vector3(-.048f, .536f, .288f);
            basePlate.RoundedBox(carbon, pivot, new Vector3(.078f, .018f, .094f), .008f);
            basePlate.RoundedBox(alloy, pivot + Vector3.up * .006f, new Vector3(.048f, .016f, .070f), .007f);
            basePlate.Commit(this, detailRoot, "Gear selector base");
            selector = NewRoot(detailRoot, "Gear Selector · Live");
            selector.localPosition = pivot + Vector3.up * .010f;
            selectorGrip = NewRoot(selector, "Selector Grip");
            selectorGrip.localPosition = Vector3.up * .094f;
            var lever = new Batch();
            lever.Line(alloy, Vector3.zero, selectorGrip.localPosition, .011f);
            lever.RoundedBox(leather, selectorGrip.localPosition, new Vector3(.059f, .039f, .047f), .014f);
            lever.Line(ivory, new Vector3(-.015f, .114f, 0f), new Vector3(.015f, .114f, 0f), .0018f);
            lever.Commit(this, selector, "Electronic gear lever");
        }

        private void BuildDoorcard(Batch b, float side, Material leather, Material suede, Material carbon,
            Material alloy, Material black, Material ivory)
        {
            float x = side * .744f;
            b.RoundedBox(carbon, new Vector3(x, .51f, -.04f), new Vector3(.054f, .345f, 1.22f), .026f);
            b.RoundedBox(leather, new Vector3(x - side * .03f, .593f, -.035f), new Vector3(.045f, .175f, 1.11f), .022f);
            b.RoundedBox(suede, new Vector3(x - side * .055f, .52f, -.04f), new Vector3(.026f, .126f, .72f), .012f);
            b.RoundedBox(leather, new Vector3(x - side * .071f, .567f, -.062f), new Vector3(.089f, .056f, .61f), .027f);
            b.Line(ambient, new Vector3(x - side * .052f, .668f, -.49f), new Vector3(x - side * .052f, .668f, .425f), .0017f);
            Stitch(b, new Vector3(x - side * .078f, .597f, -.315f), new Vector3(x - side * .078f, .597f, .19f), .009f);
            b.RoundedBox(black, new Vector3(x - side * .059f, .63f, .267f), new Vector3(.025f, .061f, .143f), .012f);
            b.Line(alloy, new Vector3(x - side * .079f, .639f, .208f), new Vector3(x - side * .079f, .639f, .311f), .007f);
            b.Line(alloy, new Vector3(x - side * .079f, .639f, .208f), new Vector3(x - side * .062f, .622f, .204f), .005f);
            for (int i = 0; i < (side < 0f ? 2 : 1); i++)
            {
                b.RoundedBox(alloy, new Vector3(x - side * .076f, .602f, .035f + i * .054f), new Vector3(.034f, .007f, .042f), .003f);
                b.RoundedBox(black, new Vector3(x - side * .076f, .607f, .035f + i * .054f), new Vector3(.025f, .006f, .031f), .002f);
            }
            Vector3 speaker = new Vector3(x - side * .032f, .421f, .365f);
            b.Disc(black, speaker, .075f, Vector3.left * side);
            b.Ring(alloy, speaker - Vector3.right * side * .002f, .073f, .076f, Vector3.left * side);
            for (int row = -5; row <= 5; row++)
                for (int col = -5; col <= 5; col++)
                {
                    Vector2 p = new Vector2(col * .010f, row * .010f);
                    if (p.sqrMagnitude > .0034f) continue;
                    b.Disc(alloy, speaker + new Vector3(-side * .003f, p.y, p.x), .0016f, Vector3.left * side, 5);
                }
            b.RoundedBox(black, new Vector3(x - side * .031f, .374f, -.25f), new Vector3(.025f, .038f, .38f), .012f);
        }

        private void BuildFootwell(Batch b, Material suede, Material alloy, Material black)
        {
            foreach (float x in new[] { -.36f, .36f })
            {
                b.RoundedBox(suede, new Vector3(x, .269f, .24f), new Vector3(.438f, .015f, .67f), .007f);
                for (int n = 0; n < 9; n++)
                    b.Line(black, new Vector3(x - .17f + n * .042f, .279f, -.015f), new Vector3(x - .17f + n * .042f, .279f, .46f), .0015f);
            }
            b.RoundedBox(alloy, new Vector3(-.575f, .317f, .525f), new Vector3(.068f, .018f, .17f), .008f, Quaternion.Euler(24f, 0f, 0f));
            for (int n = 0; n < 6; n++)
                b.RoundedBox(black, new Vector3(-.575f, .329f + n * .009f, .463f + n * .024f), new Vector3(.052f, .004f, .007f), .001f);
        }

        private void BuildPedalMotion(Material alloy, Material black)
        {
            brakePedal = NewRoot(detailRoot, "Brake Pedal · Live");
            brakePedal.localPosition = new Vector3(-.405f, .365f, .573f);
            acceleratorPedal = NewRoot(detailRoot, "Accelerator Pedal · Live");
            acceleratorPedal.localPosition = new Vector3(-.272f, .338f, .588f);
            for (int p = 0; p < 2; p++)
            {
                var b = new Batch();
                float width = p == 0 ? .083f : .052f;
                b.RoundedBox(alloy, Vector3.zero, new Vector3(width, .116f, .013f), .006f);
                for (int y = 0; y < 5; y++)
                    b.RoundedBox(black, new Vector3(0f, -.042f + y * .021f, -.008f), new Vector3(width * .78f, .006f, .004f), .0015f);
                b.Line(alloy, new Vector3(0f, .025f, .014f), new Vector3(0f, .10f, .05f), .009f);
                b.Commit(this, p == 0 ? brakePedal : acceleratorPedal, "Milled Pedal / Anti Slip Inserts");
            }
        }

        private void BuildYoke(Material leather, Material carbon, Material alloy, Material black, Material ivory)
        {
            Transform yoke = transform.Find("Tesla_Steering_Yoke");
            if (yoke == null)
            {
                yoke = NewRoot(transform, "Tesla_Steering_Yoke");
            }
            // Leave knee clearance over the low cushion and enforce exact 18 deg ergonomic resting tilt.
            yoke.localPosition = new Vector3(-.36f, .805f, .36f);
            yoke.localRotation = Quaternion.Euler(18f, 0f, 0f);
            steeringYoke = yoke;
            for (int i = 0; i < yoke.childCount; i++) yoke.GetChild(i).gameObject.SetActive(false);
            var b = new Batch();
            b.RoundedBox(carbon, Vector3.zero, new Vector3(.116f, .079f, .035f), .017f);
            b.RoundedBox(leather, new Vector3(0f, 0f, -.022f), new Vector3(.086f, .057f, .019f), .009f);
            b.Label(ivory, "T", new Vector3(0f, .002f, -.034f), .023f);
            foreach (float side in new[] { -1f, 1f })
            {
                b.RoundedBox(alloy, new Vector3(side * .10f, -.014f, .002f), new Vector3(.102f, .027f, .024f), .010f,
                    Quaternion.Euler(0f, 0f, side * -9f));
                b.RoundedBox(leather, new Vector3(side * .157f, -.008f, 0f), new Vector3(.037f, .127f, .036f), .017f,
                    Quaternion.Euler(0f, 0f, side * 11f));
                b.Line(leather, new Vector3(side * .15f, -.063f, 0f), new Vector3(side * .102f, -.070f, 0f), .017f);
                b.RoundedBox(carbon, new Vector3(side * .094f, -.015f, -.018f), new Vector3(.061f, .036f, .012f), .005f);
                b.Ring(alloy, new Vector3(side * .093f, -.012f, -.027f), .008f, .011f, Vector3.back, 16);
                b.Disc(black, new Vector3(side * .093f, -.012f, -.028f), .008f, Vector3.back, 16);
                b.Line(ivory, new Vector3(side * .093f - .004f, -.012f, -.029f), new Vector3(side * .093f + .004f, -.012f, -.029f), .0008f);
                Stitch(b, new Vector3(side * .151f, -.045f, -.020f), new Vector3(side * .165f, .04f, -.020f), .006f);
                b.RoundedBox(alloy, new Vector3(side * .124f, .024f, .034f), new Vector3(.024f, .064f, .009f), .004f);
            }
            b.RoundedBox(leather, new Vector3(0f, -.070f, 0f), new Vector3(.218f, .033f, .034f), .016f);
            roadsterYoke = NewRoot(yoke, "Roadster Yoke");
            b.Commit(this, roadsterYoke, "Aurora Leather Yoke / Paddles / Switchgear", true);

            utilityWheel = NewRoot(yoke, "Utility Steering Wheel");
            var wheel = new Batch();
            wheel.SteeringRim(leather, .165f, .018f);
            wheel.RoundedBox(black, Vector3.zero, new Vector3(.087f, .073f, .048f), .022f);
            wheel.Line(carbon, new Vector3(-.15f, 0f, .009f), new Vector3(.15f, 0f, .009f), .013f);
            wheel.Line(carbon, new Vector3(0f, -.15f, .006f), new Vector3(0f, -.029f, .006f), .011f);
            wheel.Ring(alloy, new Vector3(0f, 0f, -.025f), .017f, .020f, Vector3.back, 24);
            wheel.Commit(this, utilityWheel, "Round Leather Rim and Three Spokes", true);
        }

        private void BuildInstruments(Material glass, Material alloy, Material black, Material ivory, Material cyan, Material red)
        {
            Transform cluster = NewRoot(detailRoot, "Binnacle · Mechanical Instruments");
            cluster.localPosition = new Vector3(-.36f, .754f, .538f);
            cluster.localRotation = Quaternion.Euler(-8f, 0f, 0f);
            var b = new Batch();
            b.RoundedBox(black, Vector3.zero, new Vector3(.354f, .145f, .074f), .029f);
            b.RoundedBox(glass, new Vector3(0f, 0f, -.041f), new Vector3(.325f, .115f, .010f), .004f);
            for (int dial = 0; dial < 2; dial++)
            {
                Vector3 centre = new Vector3(dial == 0 ? -.088f : .088f, .006f, -.048f);
                b.Ring(alloy, centre, .048f, .050f, Vector3.back, 48);
                for (int tick = 0; tick <= 32; tick++)
                {
                    float a = Mathf.Lerp(-130f, 130f, tick / 32f) * Mathf.Deg2Rad;
                    Vector3 radial = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                    float inner = tick % 4 == 0 ? .0375f : .042f;
                    b.Line(tick >= 28 ? red : ivory, centre + radial * inner - Vector3.forward * .001f,
                        centre + radial * .046f - Vector3.forward * .001f, tick % 4 == 0 ? .0011f : .00065f);
                }
                b.Label(ivory, dial == 0 ? "KM/H" : "N2", centre + new Vector3(0f, -.023f, -.002f), .007f);
                b.Label(ivory, "0", centre + new Vector3(-.031f, -.027f, -.002f), .006f);
                b.Label(ivory, dial == 0 ? "640" : "100", centre + new Vector3(.030f, -.027f, -.002f), .006f);
                Transform needle = NewRoot(cluster, dial == 0 ? "Speed Needle" : "Nitrogen Pressure Needle");
                needle.localPosition = centre - Vector3.forward * .004f;
                var n = new Batch();
                n.RoundedBox(dial == 0 ? cyan : red, new Vector3(0f, .017f, 0f), new Vector3(.0018f, .037f, .0013f), .0006f);
                n.Disc(alloy, new Vector3(0f, 0f, -.001f), .0045f, Vector3.back, 16);
                n.Commit(this, needle, "Precision Needle");
                if (dial == 0) speedNeedle = needle; else pressureNeedle = needle;
            }
            b.Commit(this, cluster, "Instrument Housing / Engraved Scales");
            Material turnGreen = Finish("Emerald Turn Telltale", new Color(.10f, .96f, .42f), .04f, .5f, 1.9f);
            for (int side = -1; side <= 1; side += 2)
            {
                Transform indicator = NewRoot(cluster, side < 0 ? "Left Turn Telltale" : "Right Turn Telltale");
                indicator.localPosition = new Vector3(side * .151f, .037f, -.049f);
                var arrow = new Batch();
                arrow.Line(turnGreen, new Vector3(-.005f, 0f, 0f), new Vector3(.005f, 0f, 0f), .0010f);
                arrow.Line(turnGreen, new Vector3(side * .005f, 0f, 0f), new Vector3(-side * .001f, .0042f, 0f), .0010f);
                arrow.Line(turnGreen, new Vector3(side * .005f, 0f, 0f), new Vector3(-side * .001f, -.0042f, 0f), .0010f);
                arrow.Commit(this, indicator, "Turn Arrow");
                if (side < 0) leftIndicator = indicator; else rightIndicator = indicator;
            }
            headlightIndicator = NewRoot(cluster, "Headlight Telltale");
            headlightIndicator.localPosition = new Vector3(0f, .035f, -.049f);
            var beam = new Batch();
            beam.Ring(cyan, new Vector3(.003f, 0f, 0f), .003f, .004f, Vector3.back, 12);
            for (int i = -1; i <= 1; i++)
                beam.Line(cyan, new Vector3(-.008f, i * .003f, 0f), new Vector3(-.003f, i * .003f, 0f), .0007f);
            beam.Commit(this, headlightIndicator, "Beam Symbol");
            headlightIndicatorRenderer = headlightIndicator.GetComponentInChildren<MeshRenderer>();

            Transform screen = NewRoot(detailRoot, "Central Display · Live Telemetry");
            screen.localPosition = new Vector3(.065f, .708f, .469f);
            screen.localRotation = Quaternion.Euler(-12f, 14f, 0f);
            var bezel = new Batch();
            bezel.RoundedBox(alloy, Vector3.zero, new Vector3(.274f, .210f, .024f), .011f);
            bezel.RoundedBox(black, new Vector3(0f, 0f, -.014f), new Vector3(.262f, .198f, .014f), .006f);
            bezel.RoundedBox(glass, new Vector3(0f, 0f, -.023f), new Vector3(.247f, .182f, .005f), .002f);
            bezel.Line(alloy, new Vector3(-.111f, -.008f, -.028f), new Vector3(.111f, -.008f, -.028f), .0006f);
            bezel.Label(ivory, "KM/H", new Vector3(.088f, .032f, -.03f), .010f);
            bezel.Label(ivory, "N2", new Vector3(-.090f, -.031f, -.03f), .009f);
            bezel.Label(ivory, "BODY", new Vector3(-.082f, -.060f, -.03f), .008f);
            bezel.Label(ivory, "P R N D", new Vector3(.038f, -.079f, -.03f), .007f);
            bezel.Commit(this, screen, "Optical Screen / Etched Units");
            for (int d = 0; d < 10; d++)
            {
                var glyph = new Geometry();
                for (int segment = 0; segment < 7; segment++)
                    if ((DigitMasks[d] & (1 << segment)) != 0) AddDigitSegment(glyph, segment);
                digits[d] = Own(glyph.ToMesh("Seven Segment " + d));
            }
            for (int i = 0; i < 3; i++)
            {
                Transform digit = NewRoot(screen, "Speed Digit " + i);
                digit.localPosition = new Vector3(-.070f + i * .043f, .029f, -.030f);
                speedDigits[i] = AddMesh(digit, digits[0], cyan);
            }
            string[] gears = { "P", "R", "N", "D" };
            for (int i = 0; i < gears.Length; i++)
            {
                var glyph = new Geometry();
                glyph.Label(gears[i], Vector3.zero, .028f);
                gearGlyphs[i] = Own(glyph.ToMesh("Drive State " + gears[i]));
            }
            Transform gear = NewRoot(screen, "Gear State · Live");
            gear.localPosition = new Vector3(.098f, .070f, -.030f);
            gearDisplay = AddMesh(gear, gearGlyphs[0], ivory);
            pressureBar = MakeBar(screen, "N2 Pressure · Live", new Vector3(-.054f, -.034f, -.030f), .157f, cyan);
            conditionBar = MakeBar(screen, "Body Condition · Live", new Vector3(-.054f, -.063f, -.030f), .157f, ivory);
            for (int i = 0; i < modelBadges.Length; i++)
            {
                string text = i == 1 ? "2026" : AuroraPlayerCars.Get(i).ShortName.ToUpperInvariant();
                var lettering = new Geometry();
                lettering.Label(text, Vector3.zero, .009f);
                modelBadges[i] = Own(lettering.ToMesh(text + " Instrument Badge"));
            }
            Transform badge = NewRoot(screen, "Model Badge");
            badge.localPosition = new Vector3(-.058f, .073f, -.030f);
            modelBadge = AddMesh(badge, modelBadges[0], ivory);
            var swatch = new Batch();
            swatch.RoundedBox(ivory, Vector3.zero, new Vector3(.018f, .006f, .001f), .0004f);
            Transform swatchRoot = NewRoot(screen, "Selected Paint Sample · Live");
            swatchRoot.localPosition = new Vector3(-.103f, -.079f, -.03f);
            swatch.Commit(this, swatchRoot, "Paint Sample");
            paintSwatch = swatchRoot.GetComponentInChildren<Renderer>();
        }

        private static void AddDigitSegment(Geometry g, int segment)
        {
            Vector3[] p = { new Vector3(0f, .026f, 0f), new Vector3(.015f, .013f, 0f),
                new Vector3(.015f, -.013f, 0f), new Vector3(0f, -.026f, 0f),
                new Vector3(-.015f, -.013f, 0f), new Vector3(-.015f, .013f, 0f), Vector3.zero };
            bool horizontal = segment == 0 || segment == 3 || segment == 6;
            g.RoundedBox(p[segment], horizontal ? new Vector3(.025f, .004f, .0014f) : new Vector3(.004f, .020f, .0014f),
                .0006f, Quaternion.identity);
        }

        private Transform MakeBar(Transform parent, string name, Vector3 position, float length, Material mat)
        {
            Transform bar = NewRoot(parent, name);
            bar.localPosition = position;
            var b = new Batch();
            for (int i = 0; i < 20; i++)
                b.RoundedBox(mat, new Vector3(length * (i + .5f) / 20f, 0f, 0f), new Vector3(length / 20f - .0018f, .006f, .0012f), .0004f);
            b.Commit(this, bar, name + " Segments");
            return bar;
        }

        public void ApplyCustomization(RoadsterColorCustomizer source)
        {
            if (source == null || !built) return;
            appearance = source;
            Color paint = source.CurrentBodyColor;
            Color stitchColor = Color.Lerp(new Color(.54f, .43f, .32f), paint, .43f);
            if (accent != null) accent.color = stitchColor;
            Color glow = Color.Lerp(new Color(.19f, .62f, .76f), paint, .17f);
            if (ambient != null)
            {
                ambient.color = glow * .65f;
                SetAmbientEmission(glow * .65f);
            }
            AuroraPlayerCar model = AuroraPlayerCars.Get(source.CurrentCarModelIndex);
            bool offRoad = model.OffRoad;
            maxSpeedDialKmh = model.SpeedoMaxKmh;
            Color seatBase = model.Asset switch
            {
                "Thrust" => new Color(.082f, .056f, .055f),
                "Jeep" => new Color(.115f, .112f, .082f),
                "Buggy" => new Color(.079f, .071f, .056f),
                "Monster" => new Color(.075f, .058f, .088f),
                _ => new Color(.063f, .071f, .082f)
            };
            if (upholstery != null)
            {
                upholstery.color = Color.Lerp(seatBase, paint * .22f, .22f);
                upholstery.SetFloat("_Glossiness", offRoad ? .22f : .36f);
            }
            if (softTrim != null) softTrim.color = Color.Lerp(seatBase * .51f, paint * .16f, .16f);
            SetActive(twoSeatBulkhead, model.SeatCount == 2);
            SetActive(rearBench, model.SeatCount == 4);
            SetActive(roadsterYoke, !offRoad);
            SetActive(utilityWheel, offRoad);
            SetActive(roadsterDashMark, !offRoad);
            SetActive(driverDoorcard, !offRoad);
            SetActive(passengerDoorcard, !offRoad);
            if (modelBadge != null) modelBadge.sharedMesh = modelBadges[source.CurrentCarModelIndex];
            if (paintSwatch != null)
            {
                if (swatchProperties == null) swatchProperties = new MaterialPropertyBlock();
                swatchProperties.SetColor(ColorId, paint);
                swatchProperties.SetColor(EmissionId, paint * .35f);
                paintSwatch.SetPropertyBlock(swatchProperties);
            }
        }

        public void UpdateLiveTelemetry(
            float speedKmh,
            string gear,
            float steerNormalized,
            float throttle01,
            bool braking,
            float nitro01,
            bool headlightsOn,
            bool leftBlink,
            bool rightBlink) =>
            UpdateLiveTelemetry(speedKmh, gear, steerNormalized, throttle01, braking, nitro01,
                headlightsOn, leftBlink, rightBlink, false);

        public void UpdateLiveTelemetry(
            float speedKmh,
            string gear,
            float steerNormalized,
            float throttle01,
            bool braking,
            float nitro01,
            bool headlightsOn,
            bool leftBlink,
            bool rightBlink,
            bool highBeam)
        {
            if (!built) return;

            float dt = Time.deltaTime > 0.0001f ? Mathf.Min(Time.deltaTime, 0.05f) : 0.016f;
            float clampedSteer = Mathf.Clamp(steerNormalized, -1f, 1f);
            smoothedSteer = Mathf.Lerp(smoothedSteer, clampedSteer, 1f - Mathf.Exp(-18f * dt));
            if (Mathf.Abs(smoothedSteer) < 0.0005f && Mathf.Abs(clampedSteer) < 0.0005f) smoothedSteer = 0f;

            if (steeringYoke != null)
            {
                steeringYoke.localRotation = Quaternion.Euler(18f, 0f, -smoothedSteer * 115f);
            }

            float clampedThrottle = Mathf.Clamp01(throttle01);
            if (acceleratorPedal != null)
            {
                acceleratorPedal.localRotation = Quaternion.Euler(Mathf.Lerp(-26f, -10f, clampedThrottle), 0f, 0f);
            }
            if (brakePedal != null)
            {
                float brakeTravel = braking ? Mathf.Clamp01(liveBrakePressure > 0.01f ? liveBrakePressure : 1f) : 0f;
                brakePedal.localRotation = Quaternion.Euler(Mathf.Lerp(-24f, -8f, brakeTravel), 0f, 0f);
            }

            int clampedSpeed = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, speedKmh)), 0, 999);
            if (clampedSpeed != lastSpeedDisplayed)
            {
                lastSpeedDisplayed = clampedSpeed;
                int hundreds = (clampedSpeed / 100) % 10;
                int tens = (clampedSpeed / 10) % 10;
                int ones = clampedSpeed % 10;

                if (speedDigits[0] != null)
                {
                    bool showHundreds = clampedSpeed >= 100;
                    if (speedDigits[0].gameObject.activeSelf != showHundreds) speedDigits[0].gameObject.SetActive(showHundreds);
                    speedDigits[0].sharedMesh = digits[hundreds];
                }
                if (speedDigits[1] != null)
                {
                    bool showTens = clampedSpeed >= 10;
                    if (speedDigits[1].gameObject.activeSelf != showTens) speedDigits[1].gameObject.SetActive(showTens);
                    speedDigits[1].sharedMesh = digits[tens];
                }
                if (speedDigits[2] != null)
                {
                    if (!speedDigits[2].gameObject.activeSelf) speedDigits[2].gameObject.SetActive(true);
                    speedDigits[2].sharedMesh = digits[ones];
                }
            }

            if (speedNeedle != null)
            {
                float speedRatio = Mathf.Clamp01(speedKmh / Mathf.Max(120f, maxSpeedDialKmh));
                speedNeedle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(130f, -130f, speedRatio));
            }

            int gearIdx = 3; // "D"
            if (!string.IsNullOrEmpty(gear))
            {
                switch (gear[0])
                {
                    case 'P': case 'p': gearIdx = 0; break;
                    case 'R': case 'r': gearIdx = 1; break;
                    case 'N': case 'n': gearIdx = 2; break;
                    default: gearIdx = 3; break;
                }
            }
            if (gearDisplay != null && gearIdx != lastGearIndex && gearIdx >= 0 && gearIdx < gearGlyphs.Length)
            {
                lastGearIndex = gearIdx;
                gearDisplay.sharedMesh = gearGlyphs[gearIdx];
            }

            float clampedNitro = Mathf.Clamp01(nitro01);
            if (pressureBar != null)
            {
                pressureBar.localScale = new Vector3(Mathf.Max(0.001f, clampedNitro), 1f, 1f);
            }
            if (pressureNeedle != null)
            {
                pressureNeedle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(130f, -130f, clampedNitro));
            }

            SetActive(headlightIndicator, headlightsOn);
            ApplyHeadlightIndicatorTone(highBeam);
            SetActive(leftIndicator, leftBlink);
            SetActive(rightIndicator, rightBlink);
            UpdateAmbientForLights(headlightsOn, highBeam);
        }

        public void UpdateVehicleLightState(bool headlightsOn, bool braking, float brakeIntensity01, bool highBeam = false)
        {
            liveBrakePressure = braking ? Mathf.Clamp01(brakeIntensity01) : 0f;
            SetActive(headlightIndicator, headlightsOn);
            ApplyHeadlightIndicatorTone(highBeam);
            UpdateAmbientForLights(headlightsOn, highBeam);
        }

        private void ApplyHeadlightIndicatorTone(bool highBeam)
        {
            if (headlightIndicatorRenderer == null) return;
            Material desired = highBeam ? headlightHighMat : headlightLowMat;
            if (desired != null && headlightIndicatorRenderer.sharedMaterial != desired)
            {
                headlightIndicatorRenderer.sharedMaterial = desired;
            }
        }

        private void UpdateAmbientForLights(bool headlightsOn, bool highBeam = false)
        {
            if (ambient != null)
            {
                Color glow = appearance != null
                    ? Color.Lerp(new Color(.19f, .62f, .76f), appearance.CurrentBodyColor, .17f)
                    : new Color(.19f, .62f, .76f);
                SetAmbientEmission(glow * (headlightsOn ? (highBeam ? .95f : .80f) : .45f));
            }
        }

        private void SetAmbientEmission(Color emission)
        {
            if (ambient == null || (hasLastAmbientEmission && lastAmbientEmission.Equals(emission))) return;
            ambient.SetColor(EmissionId, emission);
            lastAmbientEmission = emission;
            hasLastAmbientEmission = true;
        }

        private void LateUpdate()
        {
            if (!built || vehicleRoot == null) return;
            bool followDriver = driverDoorcard != null && driverDoorcard.gameObject.activeSelf;
            bool followPassenger = passengerDoorcard != null && passengerDoorcard.gameObject.activeSelf;
            if (!followDriver && !followPassenger) return;
            // The card remains a cockpit descendant so renderer collection cannot
            // accidentally repaint it. Follow the native visual hinge after its
            // execution-order-200 update; never reparent into disposable door roots.
            if (((followDriver && doorVisualHinge == null) || (followPassenger && passengerVisualHinge == null)) &&
                Time.unscaledTime >= nextHingeLookup)
            {
                nextHingeLookup = Time.unscaledTime + .4f;
                if (followDriver && doorVisualHinge == null)
                    doorVisualHinge = vehicleRoot.Find("TeslaRoadster_3D_Mesh/DriverDoor_VisualHinge");
                if (followPassenger && passengerVisualHinge == null)
                    passengerVisualHinge = vehicleRoot.Find("TeslaRoadster_3D_Mesh/PassengerDoor_VisualHinge");
            }
            if (followDriver)
            {
                Quaternion q = doorVisualHinge != null ? doorVisualHinge.localRotation : Quaternion.identity;
                Vector3 hinge = doorVisualHinge != null ? doorVisualHinge.localPosition : DoorHinge;
                driverDoorcard.localRotation = q;
                driverDoorcard.localPosition = hinge - q * hinge;
            }
            if (followPassenger)
            {
                Quaternion q = passengerVisualHinge != null ? passengerVisualHinge.localRotation : Quaternion.identity;
                Vector3 hinge = passengerVisualHinge != null ? passengerVisualHinge.localPosition : new Vector3(.90f, .55f, .78f);
                passengerDoorcard.localRotation = q;
                passengerDoorcard.localPosition = hinge - q * hinge;
            }
        }

        private void SetParkedInstruments()
        {
            if (speedNeedle != null) speedNeedle.localRotation = Quaternion.Euler(0f, 0f, 130f);
            if (pressureNeedle != null) pressureNeedle.localRotation = Quaternion.Euler(0f, 0f, 130f);
            if (pressureBar != null) pressureBar.localScale = new Vector3(.001f, 1f, 1f);
            if (conditionBar != null) conditionBar.localScale = Vector3.one;
            if (brakePedal != null) brakePedal.localRotation = Quaternion.Euler(-24f, 0f, 0f);
            if (acceleratorPedal != null) acceleratorPedal.localRotation = Quaternion.Euler(-26f, 0f, 0f);
            SetActive(leftIndicator, false);
            SetActive(rightIndicator, false);
            SetActive(headlightIndicator, false);
            foreach (MeshFilter digit in speedDigits)
            {
                if (digit != null) digit.sharedMesh = digits[0];
            }
            if (gearDisplay != null) gearDisplay.sharedMesh = gearGlyphs[0];
        }

        private void Stitch(Batch b, Vector3 from, Vector3 to, float pitch)
        {
            int count = Mathf.Max(1, Mathf.FloorToInt(Vector3.Distance(from, to) / pitch));
            for (int i = 0; i < count; i++)
                b.Line(accent, Vector3.Lerp(from, to, (i + .12f) / count), Vector3.Lerp(from, to, (i + .70f) / count), .0008f, 4);
        }

        private Material Finish(string name, Color color, float metallic, float gloss, float emission = 0f)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(shader) { name = "Aurora Cabin · " + name, hideFlags = HideFlags.DontSave };
            mat.color = color;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (emission > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(EmissionId, color * emission);
            }
            mat.enableInstancing = true;
            ownedMaterials.Add(mat);
            return mat;
        }

        public static Material GetCarbonMaterial()
        {
            if (sharedTubCarbon != null) return sharedTubCarbon;
            Shader shader = Shader.Find("Metropolis/WheelPBR") ?? Shader.Find("Standard");
            sharedTubCarbon = new Material(shader) { name = "Aurora Monocoque · Twill Carbon", hideFlags = HideFlags.DontSave };
            ConfigureCarbonMaterial(sharedTubCarbon);
            return sharedTubCarbon;
        }

        /// <summary>Shared tile textures only; never modifies an imported mesh/UV or creates per-frame textures.</summary>
        public static void ConfigureCarbonMaterial(Material material)
        {
            if (material == null) return;
            EnsureSurfaceTextures();
            material.color = new Color(.31f, .34f, .38f);
            material.mainTexture = carbonAlbedo;
            material.mainTextureScale = new Vector2(36f, 36f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", .27f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .58f);
            SetNormal(material, carbonNormal, .4f, new Vector2(36f, 36f));
        }

        public static void ConfigureBrushedMaterial(Material material, float strength = .16f)
        {
            if (material == null) return;
            SetNormal(material, GetBrushedNormal(), strength, new Vector2(1f, 1f));
        }

        /// <summary>Microprismatic optics on the real imported lamp surfaces in both models.</summary>
        public static void ConfigureLampMaterial(Material material, bool rear)
        {
            if (material == null) return;
            EnsureOpticalTextures();
            material.mainTexture = rear ? rearLensAlbedo : frontLensAlbedo;
            material.mainTextureScale = Vector2.one;
            if (material.HasProperty("_EmissionMap"))
            {
                material.SetTexture("_EmissionMap", rear ? rearLensEmission : frontLensEmission);
                material.SetTextureScale("_EmissionMap", Vector2.one);
                material.EnableKeyword("_EMISSION");
            }
            SetNormal(material, lensNormal, .18f, Vector2.one);
        }

        private static void EnsureOpticalTextures()
        {
            if (frontLensAlbedo != null) return;
            const int width = 128, height = 32;
            frontLensAlbedo = OpticalTile("Matrix LED · Smoked Optics", width, height, false);
            frontLensEmission = OpticalTile("Matrix LED · Emitter Mask", width, height, true);
            rearLensAlbedo = OpticalTile("Ruby OLED · Optical Louvres", width, height, false);
            rearLensEmission = OpticalTile("Ruby OLED · Ribbon Mask", width, height, true);
            lensNormal = OpticalTile("Lamp Microprism · Normal", width, height, true);
            var front = new Color[width * height]; var frontEmission = new Color[width * height];
            var back = new Color[width * height]; var backEmission = new Color[width * height];
            var normals = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    float v = y / (float)(height - 1);
                    float cell = Mathf.Abs(Mathf.Repeat(x / (float)width * 16f, 1f) - .5f) * 2f;
                    float housing = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - cell) * 2.8f));
                    float optic = housing * Mathf.Exp(-Mathf.Pow((v - .47f) * 5.7f, 2f));
                    float rail = Mathf.Exp(-Mathf.Pow((v - .85f) * 30f, 2f));
                    float frontValue = Mathf.Clamp01(.035f + optic * .75f + rail * .92f);
                    float ribbon = Mathf.Exp(-Mathf.Pow((v - .50f) * 3.3f, 4f));
                    float louvre = .83f + .17f * Mathf.Cos(x * Mathf.PI * .5f);
                    float rearValue = .04f + ribbon * louvre * .96f;
                    front[i] = new Color(.13f + optic * .66f + rail * .16f, .14f + optic * .69f + rail * .16f, .16f + optic * .73f + rail * .16f);
                    frontEmission[i] = new Color(frontValue, frontValue, frontValue, 1f);
                    back[i] = new Color(.22f + rearValue * .70f, .22f + rearValue * .70f, .22f + rearValue * .70f, 1f);
                    backEmission[i] = new Color(rearValue, rearValue, rearValue, 1f);
                    normals[i] = PackedNormal(Mathf.Sin(x * Mathf.PI * .5f) * .065f, Mathf.Cos(y * Mathf.PI * .25f) * .035f);
                }
            frontLensAlbedo.SetPixels(front); frontLensAlbedo.Apply(true, true);
            frontLensEmission.SetPixels(frontEmission); frontLensEmission.Apply(true, true);
            rearLensAlbedo.SetPixels(back); rearLensAlbedo.Apply(true, true);
            rearLensEmission.SetPixels(backEmission); rearLensEmission.Apply(true, true);
            lensNormal.SetPixels(normals); lensNormal.Apply(true, true);
        }

        private static Texture2D OpticalTile(string name, int width, int height, bool linear)
        {
            return new Texture2D(width, height, TextureFormat.RGBA32, true, linear)
            { name = "Aurora · " + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
                anisoLevel = 4, hideFlags = HideFlags.DontSave };
        }

        private static void SetNormal(Material material, Texture2D texture, float strength, Vector2 tiling)
        {
            if (!material.HasProperty("_BumpMap")) return;
            material.SetTexture("_BumpMap", texture);
            material.SetTextureScale("_BumpMap", tiling);
            if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", strength);
            material.EnableKeyword("_NORMALMAP");
        }

        private static Texture2D GetLeatherNormal() { EnsureSurfaceTextures(); return leatherNormal; }
        private static Texture2D GetBrushedNormal() { EnsureSurfaceTextures(); return brushedNormal; }

        private static void EnsureSurfaceTextures()
        {
            if (carbonAlbedo != null) return;
            const int size = 128;
            carbonAlbedo = Tile("Twill Carbon · Albedo", size, false);
            carbonNormal = Tile("Twill Carbon · Normal", size, true);
            leatherNormal = Tile("Nappa Grain · Normal", size, true);
            brushedNormal = Tile("Machined Metal · Normal", size, true);
            var albedo = new Color[size * size];
            var carbon = new Color[size * size];
            var leather = new Color[size * size];
            var brushed = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    bool warp = ((x / 16 + y / 16) & 3) < 2;
                    float fibre = (warp ? x : y) % 16 / 16f;
                    float wave = Mathf.Sin(fibre * Mathf.PI);
                    float light = (warp ? .23f : .30f) + wave * .12f + Mathf.Sin((warp ? x : y) * Mathf.PI) * .006f;
                    albedo[i] = new Color(light, light * 1.025f, light * 1.06f, 1f);
                    float slope = Mathf.Cos(fibre * Mathf.PI) * .20f;
                    carbon[i] = PackedNormal(warp ? slope : .015f, warp ? .015f : slope);
                    float grainX = Mathf.PerlinNoise(x * .43f, y * .43f) - .5f;
                    float grainY = Mathf.PerlinNoise((x + 31) * .43f, (y + 17) * .43f) - .5f;
                    leather[i] = PackedNormal(grainX * .23f, grainY * .23f);
                    brushed[i] = PackedNormal(Mathf.Sin(y * 2.4f) * .045f, Mathf.Sin(y * 1.2f) * .065f);
                }
            carbonAlbedo.SetPixels(albedo); carbonAlbedo.Apply(true, true);
            carbonNormal.SetPixels(carbon); carbonNormal.Apply(true, true);
            leatherNormal.SetPixels(leather); leatherNormal.Apply(true, true);
            brushedNormal.SetPixels(brushed); brushedNormal.Apply(true, true);
        }

        private static Color PackedNormal(float x, float y)
        {
            Vector3 n = new Vector3(x, y, 1f).normalized;
            // DXT5nm and RGB unpack paths both receive the X component correctly.
            return new Color(1f, n.y * .5f + .5f, n.z * .5f + .5f, n.x * .5f + .5f);
        }

        private static Texture2D Tile(string name, int size, bool linear)
        {
            return new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
            { name = "Aurora · " + name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear,
                anisoLevel = 4, hideFlags = HideFlags.DontSave };
        }

        private Mesh Own(Mesh mesh) { ownedMeshes.Add(mesh); return mesh; }
        private static Transform NewRoot(Transform parent, string name)
        {
            var root = new GameObject(name) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            return root.transform;
        }

        private static void SetActive(Transform target, bool value)
        {
            if (target != null && target.gameObject.activeSelf != value) target.gameObject.SetActive(value);
        }

        private static MeshFilter AddMesh(Transform target, Mesh mesh, Material material, bool castsShadows = false)
        {
            var filter = target.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = target.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castsShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return filter;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < ownedMeshes.Count; i++) RoadsterQuickSetup.SafeDestroy(ownedMeshes[i]);
            for (int i = 0; i < ownedMaterials.Count; i++) RoadsterQuickSetup.SafeDestroy(ownedMaterials[i]);
            ownedMeshes.Clear(); ownedMaterials.Clear();
        }

        private sealed class Batch
        {
            private readonly Dictionary<Material, Geometry> groups = new Dictionary<Material, Geometry>();
            private Geometry For(Material m)
            {
                if (!groups.TryGetValue(m, out Geometry geometry)) { geometry = new Geometry(); groups.Add(m, geometry); }
                return geometry;
            }
            public void RoundedBox(Material m, Vector3 p, Vector3 size, float r, Quaternion? rotation = null)
                => For(m).RoundedBox(p, size, r, rotation ?? Quaternion.identity);
            public void Line(Material m, Vector3 a, Vector3 b, float radius, int sides = 6) => For(m).Line(a, b, radius, sides);
            public void Disc(Material m, Vector3 p, float radius, Vector3 normal, int sides = 32) => For(m).Ring(p, 0f, radius, normal, sides);
            public void Ring(Material m, Vector3 p, float inner, float outer, Vector3 normal, int sides = 32) => For(m).Ring(p, inner, outer, normal, sides);
            public void SteeringRim(Material m, float radius, float gripRadius) => For(m).SteeringRim(radius, gripRadius);
            public void Label(Material m, string text, Vector3 p, float height) => For(m).Label(text, p, height);
            public void Dashboard(Material m, Vector2[] section) => For(m).Dashboard(section);
            public void Commit(RoadsterCabinDetail owner, Transform parent, string name, bool castsShadows = false)
            {
                foreach (KeyValuePair<Material, Geometry> group in groups)
                {
                    Transform target = NewRoot(parent, name + " · " + group.Key.name);
                    Mesh mesh = owner.Own(group.Value.ToMesh(name));
                    AddMesh(target, mesh, group.Key, castsShadows && !group.Key.IsKeywordEnabled("_EMISSION"));
                }
            }
        }

        private sealed class Geometry
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> triangles = new List<int>();

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave,
                    indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds(); mesh.RecalculateTangents();
                return mesh;
            }

            private void Vertex(Vector3 p, Vector3 n, Vector2 uv) { vertices.Add(p); normals.Add(n); uvs.Add(uv); }
            private void Quad(int a, int b, int c, int d)
            { triangles.Add(a); triangles.Add(b); triangles.Add(c); triangles.Add(a); triangles.Add(c); triangles.Add(d); }

            public void RoundedBox(Vector3 p, Vector3 size, float radius, Quaternion rotation)
            {
                Vector3 half = size * .5f;
                float r = Mathf.Max(.0001f, Mathf.Min(radius, Mathf.Min(half.x, Mathf.Min(half.y, half.z))));
                Vector3 core = half - Vector3.one * r;
                for (int face = 0; face < 6; face++)
                {
                    int axis = face / 2;
                    float side = face % 2 == 0 ? 1f : -1f;
                    Vector3 normal = axis == 0 ? Vector3.right * side : axis == 1 ? Vector3.up * side : Vector3.forward * side;
                    Vector3 u = axis == 0 ? Vector3.forward : Vector3.right;
                    Vector3 v = Vector3.Cross(normal, u);
                    float hu = Mathf.Abs(Vector3.Dot(half, u)), hv = Mathf.Abs(Vector3.Dot(half, v));
                    float hn = Mathf.Abs(Vector3.Dot(half, normal));
                    int first = vertices.Count;
                    for (int y = 0; y < 4; y++)
                        for (int x = 0; x < 4; x++)
                        {
                            float ux = x == 0 ? -hu : x == 1 ? -hu + r : x == 2 ? hu - r : hu;
                            float vy = y == 0 ? -hv : y == 1 ? -hv + r : y == 2 ? hv - r : hv;
                            Vector3 cube = normal * hn + u * ux + v * vy;
                            Vector3 clamped = new Vector3(Mathf.Clamp(cube.x, -core.x, core.x), Mathf.Clamp(cube.y, -core.y, core.y), Mathf.Clamp(cube.z, -core.z, core.z));
                            Vector3 n = (cube - clamped).normalized;
                            Vertex(p + rotation * (clamped + n * r), rotation * n, new Vector2(ux, vy));
                        }
                    for (int y = 0; y < 3; y++)
                        for (int x = 0; x < 3; x++)
                        {
                            int i = first + y * 4 + x;
                            Quad(i, i + 1, i + 5, i + 4);
                        }
                }
            }

            public void Line(Vector3 a, Vector3 b, float radius, int sides)
            {
                Vector3 axis = (b - a).normalized;
                if (axis.sqrMagnitude < .5f) return;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.right : Vector3.up).normalized;
                Vector3 v = Vector3.Cross(axis, u);
                int first = vertices.Count;
                float length = Vector3.Distance(a, b);
                for (int i = 0; i <= sides; i++)
                {
                    float angle = i * Mathf.PI * 2f / sides;
                    Vector3 n = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                    Vertex(a + n * radius, n, new Vector2(i / (float)sides, 0f));
                    Vertex(b + n * radius, n, new Vector2(i / (float)sides, length));
                    if (i < sides) { int j = first + i * 2; Quad(j, j + 2, j + 3, j + 1); }
                }
            }

            public void Ring(Vector3 p, float inner, float outer, Vector3 normal, int sides)
            {
                normal.Normalize();
                Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) > .9f ? Vector3.right : Vector3.up).normalized;
                Vector3 v = Vector3.Cross(normal, u);
                int first = vertices.Count;
                for (int i = 0; i <= sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides;
                    Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    Vertex(p + radial * inner, normal, new Vector2(Mathf.Cos(a) * inner, Mathf.Sin(a) * inner));
                    Vertex(p + radial * outer, normal, new Vector2(Mathf.Cos(a) * outer, Mathf.Sin(a) * outer));
                    if (i < sides) { int j = first + i * 2; Quad(j, j + 1, j + 3, j + 2); }
                }
            }

            public void SteeringRim(float radius, float gripRadius)
            {
                const int ringSegments = 64;
                const int gripSegments = 12;
                int first = vertices.Count;
                for (int ring = 0; ring <= ringSegments; ring++)
                {
                    float u = ring / (float)ringSegments;
                    float circle = u * Mathf.PI * 2f;
                    Vector3 radial = new Vector3(Mathf.Cos(circle), Mathf.Sin(circle), 0f);
                    for (int grip = 0; grip <= gripSegments; grip++)
                    {
                        float v = grip / (float)gripSegments;
                        float cross = v * Mathf.PI * 2f;
                        Vector3 normal = radial * Mathf.Cos(cross) + Vector3.forward * Mathf.Sin(cross);
                        Vertex(radial * radius + normal * gripRadius, normal, new Vector2(u, v));
                        if (ring >= ringSegments || grip >= gripSegments) continue;
                        int current = first + ring * (gripSegments + 1) + grip;
                        int next = current + gripSegments + 1;
                        Quad(current, next, next + 1, current + 1);
                    }
                }
            }

            public void Dashboard(Vector2[] section)
            {
                int first = vertices.Count;
                const int slices = 24;
                for (int x = 0; x <= slices; x++)
                {
                    float t = x / (float)slices;
                    float px = Mathf.Lerp(-.722f, .722f, t);
                    float roll = Mathf.Cos(px * 2.9f) * .012f;
                    for (int j = 0; j <= section.Length; j++)
                    {
                        Vector2 p = section[j % section.Length];
                        Vector2 before = section[(j + section.Length - 1) % section.Length];
                        Vector2 after = section[(j + 1) % section.Length];
                        Vector2 tangent = (after - before).normalized;
                        Vector3 n = new Vector3(0f, tangent.y, -tangent.x);
                        Vertex(new Vector3(px, p.x + roll, p.y + Mathf.Abs(px) * .025f), n, new Vector2(px, j * .10f));
                        if (x < slices && j < section.Length)
                        {
                            int i = first + x * (section.Length + 1) + j;
                            Quad(i, i + 1, i + section.Length + 2, i + section.Length + 1);
                        }
                    }
                }
                for (int end = 0; end < 2; end++)
                {
                    float px = end == 0 ? -.722f : .722f;
                    float roll = Mathf.Cos(px * 2.9f) * .012f;
                    Vector3 normal = end == 0 ? Vector3.left : Vector3.right;
                    Vector2 centre = Vector2.zero;
                    foreach (Vector2 p in section) centre += p;
                    centre /= section.Length;
                    int cap = vertices.Count;
                    Vertex(new Vector3(px, centre.x + roll, centre.y + Mathf.Abs(px) * .025f), normal, centre);
                    foreach (Vector2 p in section)
                        Vertex(new Vector3(px, p.x + roll, p.y + Mathf.Abs(px) * .025f), normal, p);
                    for (int j = 0; j < section.Length; j++)
                    {
                        int a = cap + j + 1, b = cap + (j + 1) % section.Length + 1;
                        triangles.Add(cap); triangles.Add(end == 0 ? b : a); triangles.Add(end == 0 ? a : b);
                    }
                }
            }

            // Compact vector lettering is built once as physical phosphor/strokes.
            // No camera-facing UI, font atlases, faux paragraphs, or runtime strings.
            public void Label(string text, Vector3 p, float height)
            {
                float cell = height / 7f;
                float advance = cell * 6f;
                float left = -(text.Length * advance - cell) * .5f;
                for (int c = 0; c < text.Length; c++)
                {
                    string glyph = Glyph(text[c]);
                    for (int y = 0; y < 7; y++)
                        for (int x = 0; x < 5; x++)
                        {
                            if (glyph[y * 5 + x] != '1') continue;
                            float xx = left + c * advance + (x + .5f) * cell;
                            float yy = (3f - y) * cell;
                            int i = vertices.Count;
                            float r = cell * .43f;
                            Vertex(p + new Vector3(xx - r, yy - r, 0f), Vector3.back, new Vector2(0f, 0f));
                            Vertex(p + new Vector3(xx - r, yy + r, 0f), Vector3.back, new Vector2(0f, 1f));
                            Vertex(p + new Vector3(xx + r, yy + r, 0f), Vector3.back, new Vector2(1f, 1f));
                            Vertex(p + new Vector3(xx + r, yy - r, 0f), Vector3.back, new Vector2(1f, 0f));
                            Quad(i, i + 1, i + 2, i + 3);
                        }
                }
            }

            private static string Glyph(char c)
            {
                switch (c)
                {
                    case 'A': return "01110100011000111111100011000110001";
                    case 'B': return "11110100011000111110100011000111110";
                    case 'C': return "01111100001000010000100001000001111";
                    case 'D': return "11110100011000110001100011000111110";
                    case 'E': return "11111100001000011110100001000011111";
                    case 'G': return "01110100011000010111100011000101110";
                    case 'H': return "10001100011000111111100011000110001";
                    case 'I': return "11111001000010000100001000010011111";
                    case 'J': return "00111000100001000010100101001001100";
                    case 'K': return "10001100101010011000101001001010001";
                    case 'L': return "10000100001000010000100001000011111";
                    case 'M': return "10001110111010110101100011000110001";
                    case 'N': return "10001110011010110011100011000110001";
                    case 'O': return "01110100011000110001100011000101110";
                    case 'P': return "11110100011000111110100001000010000";
                    case 'R': return "11110100011000111110101001001010001";
                    case 'S': return "01111100001000001110000010000111110";
                    case 'T': return "11111001000010000100001000010000100";
                    case 'U': return "10001100011000110001100011000101110";
                    case 'X': return "10001100010101000100010101000110001";
                    case 'Y': return "10001100010101000100001000010000100";
                    case '/': return "00001000100001000100010000100010000";
                    case '0': return "01110100011001110101110011000101110";
                    case '1': return "00100011000010000100001000010001110";
                    case '2': return "01110100010000100010001000100011111";
                    case '3': return "11110000010000101110000010000111110";
                    case '4': return "10001100011000111111000010000100001";
                    case '6': return "01110100001000011110100011000101110";
                    default: return "00000000000000000000000000000000000";
                }
            }
        }
    }
}
