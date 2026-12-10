#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraWalkaroundRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> Results = new List<string>();
        private static IEnumerator run;
        private static bool waitingForExit, succeeded, oldReload;
        private static EnterPlayModeOptions oldOptions;
        private static double deadline;

        public static void RunBatch()
        {
            oldReload = EditorSettings.enterPlayModeOptionsEnabled;
            oldOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSceneManager.OpenScene("Assets/01_Canh/MainScene.unity");
            Results.Clear();
            run = Exercise();
            deadline = EditorApplication.timeSinceStartup + 130d;
            waitingForExit = false;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            try
            {
                if (waitingForExit)
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Complete();
                    return;
                }
                EditorApplication.QueuePlayerLoopUpdate();
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Walkaround regression timed out.");
                if (!run.MoveNext()) Finish(true);
            }
            catch (Exception error)
            {
                Results.Add("FAIL: " + error);
                if (waitingForExit) Complete();
                else Finish(false);
            }
        }

        private static IEnumerator Exercise()
        {
            AuroraGameModeController game = null;
            AuroraIslandCamera camera = null;
            RoadsterIslandDrive driver = null;
            while (game == null || camera == null || driver == null)
            {
                yield return null;
                game = AuroraGameModeController.Current;
                camera = Object.FindAnyObjectByType<AuroraIslandCamera>();
                driver = Object.FindAnyObjectByType<RoadsterIslandDrive>();
            }
            game.StartMode(AuroraPlayMode.FreeRoam);
            var settings = AuroraGameSettings.Instance;
            settings.ShowSideMirrors = false;
            AuroraStreetTraffic traffic = Object.FindAnyObjectByType<AuroraStreetTraffic>();
            Require(traffic != null, "The shipped town traffic must exist.");
            int low = SetDensity(0), standard = SetDensity(1), high = SetDensity(2);
            Require(standard - low >= 25 && high - standard >= 25, $"Downtown density should increase sustainably ({low}/{standard}/{high}).");
            Require(SetDensity(1) == standard && SetDensity(0) == low && SetDensity(1) == standard,
                "Changing the density in both directions must keep the baseline population and avoid duplicates.");
            Results.Add($"PASS: live shipped walking populations: {low} low, {standard} standard, {high} high.");

            int SetDensity(int density)
            {
                settings.PedestrianDensity = density;
                settings.ApplyAll();
                int count = 0;
                foreach (object actor in (IList)Read(traffic, "actors"))
                    if (((AuroraStreetTraffic.Lane)Read(actor, "lane")).walking) count++;
                return count;
            }

            object walk = Read(camera, "walkaround");
            var customizer = driver.GetComponent<RoadsterColorCustomizer>();
            var body = driver.GetComponent<Rigidbody>();
            // An isolated flat driveway keeps the five door checks repeatable.
            Vector3 floor = new Vector3(-40f, 500f, 40f);
            GameObject pad = Box("Audit walkaround driveway", floor - Vector3.up * .5f, new Vector3(32f, 1f, 32f));
            var padMaterial = new Material(Shader.Find("Standard")) { color = new Color(.255f, .29f, .33f) };
            pad.GetComponent<MeshRenderer>().sharedMaterial = padMaterial;
            string fixtureRoot = Directory.GetParent(Application.dataPath).FullName;
            string captureDirectory = Path.Combine(fixtureRoot, "AuroraVehicleAccessReview", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            bool savePictures = File.Exists(Path.Combine(fixtureRoot, "AuroraFullAudit.fixture"));
            if (savePictures) Directory.CreateDirectory(captureDirectory);
            for (int i = 0; i < RoadsterColorCustomizer.CarModelNames.Length; i++)
            {
                string name = RoadsterColorCustomizer.CarModelNames[i];
                customizer.ApplyCarModel(i);
                driver.TeleportToPose(floor + Vector3.up * .1f, Vector3.forward);
                for (int settled = 0; settled < 12; settled++) yield return null;
                if (i == 0)
                {
                    body.linearVelocity = Vector3.forward * 14f;
                    Require(!(bool)Call(walk, "Interact"), "An exit request must be rejected while the vehicle is moving quickly.");
                    body.linearVelocity = Vector3.zero;
                    var obstruction = Box("Audit blocked door", driver.transform.TransformPoint(new Vector3(-2.3f, 1f, .1f)),
                        new Vector3(2.5f, 2.5f, 3f));
                    Require(!(bool)Call(walk, "Interact") && !driver.IsShowcaseParked,
                        "An obstructed exit must keep the driver in control of the car.");
                    obstruction.SetActive(false);
                    Object.Destroy(obstruction);
                }

                bool started = (bool)Call(walk, "Interact");
                RoadsterDoor roadsterDoor = driver.GetComponent<RoadsterDoor>();
                string diagnostics = i < 2 ? roadsterDoor?.MechanismDiagnostics : (string)Read(Read(walk, "offroadDoor"), "LastIssue");
                Require(started, $"{name} must accept a clear driver-door exit: {Read(walk, "feedback")}. {diagnostics}");
                Require(driver.IsShowcaseParked && body.isKinematic, name + " must park while outside.");
                IEnumerator open = Wait(() => Read(walk, "phase").ToString() == "Exiting", name + " door opens");
                while (open.MoveNext()) yield return null;
                if (i >= 2)
                {
                    object door = Read(walk, "offroadDoor");
                    Transform leaf = (Transform)Read(door, "leaf");
                    Require(leaf != null && leaf.localPosition.x < 0f && leaf.childCount >= 2,
                        $"{name} uses separate moving meshes on its left door (hinge={leaf?.localPosition}, parts={leaf?.childCount}).");
                }
                IEnumerator exit = Wait(() => Read(walk, "phase").ToString() == "Walking", name + " exit completes");
                while (exit.MoveNext()) yield return null;
                var walker = (CharacterController)Read(walk, "walker");
                Require(walker.enabled && walker.gameObject.activeInHierarchy && ReferenceEquals(Read(traffic, "footPlayer"), walker),
                    name + " registers the physical pedestrian and hides cockpit controls.");
                Vector3 exitPoint = walker.transform.position;

                if (i == 0)
                {
                    var wall = Box("Audit pedestrian wall", exitPoint + Vector3.forward * 1.45f + Vector3.up,
                        new Vector3(3f, 2f, .20f));
                    for (int n = 0; n < 20; n++) Call(walk, "Step", .04f, Vector2.up, true, false);
                    float z = (walker.transform.position - exitPoint).z;
                    Require(z > .45f && z < 1.43f, $"The player must advance and stop at a wall (distance {z:F2}).");
                    wall.SetActive(false);
                    Object.Destroy(wall);
                    PlaceWalker(walker, exitPoint + Vector3.forward * 8f);
                    Require(!(bool)Call(walk, "Interact"), "A distant vehicle cannot be re-entered by pressing F.");
                    PlaceWalker(walker, exitPoint);
                }

                IEnumerator closed = Wait(() => (bool)Read(walk, "DoorClosed"), name + " parked door closes");
                while (closed.MoveNext()) yield return null;

                object profile = Read(driver, "VehicleModel");
                int seats = (int)Read(profile, "SeatCount");
                string cargo = Read(profile, "Cargo").ToString();
                Require(seats == (i == 2 ? 4 : 2), name + " has the correct number of seats.");
                string[] expectedCargo = { "FrontTrunk", "FrontTrunk", "RearTrunk", "None", "PickupTailgate" };
                Require(cargo == expectedCargo[i], name + " has the correct cargo arrangement.");
                Type accessType = Read(walk, "activeSeat").GetType();
                Vector3 size = (Vector3)Read(profile, "Size");

                object driverAccess = Enum.ToObject(accessType, 0);
                object passengerAccess = Enum.ToObject(accessType, 1);
                Require((bool)Call(walk, "ToggleNearbyPanel"), name + " opens the driver door without starting an entry.");
                IEnumerator driverLeaf = Wait(() => (bool)Call(walk, "IsPanelOpen", driverAccess), name + " manually opens driver door");
                while (driverLeaf.MoveNext()) yield return null;
                PlaceWalker(walker, BesideSeat(passengerAccess, 1));
                Require((bool)Call(walk, "ToggleNearbyPanel"), name + " opens the passenger door independently.");
                IEnumerator twoLeaves = Wait(() => (bool)Call(walk, "IsPanelOpen", driverAccess) &&
                    (bool)Call(walk, "IsPanelOpen", passengerAccess), name + " keeps both independent doors open");
                while (twoLeaves.MoveNext()) yield return null;
                if (seats == 4)
                {
                    for (int slot = 2; slot < seats; slot++)
                    {
                        object rear = Enum.ToObject(accessType, slot);
                        PlaceWalker(walker, BesideSeat(rear, slot));
                        Require((bool)Call(walk, "ToggleNearbyPanel"), name + " opens " + rear + " while the front doors stay open.");
                        IEnumerator openRear = Wait(() => (bool)Call(walk, "IsPanelOpen", rear), name + " rear door opens");
                        while (openRear.MoveNext()) yield return null;
                    }
                    Require((bool)Call(walk, "IsPanelOpen", driverAccess) && (bool)Call(walk, "IsPanelOpen", passengerAccess),
                        "All four Jeep side doors can remain open together.");
                }

                if (cargo != "None")
                {
                    object cargoAccess = Enum.ToObject(accessType, 4);
                    float z = (size.z * .5f + 2.03f) * (cargo == "FrontTrunk" ? 1f : -1f);
                    PlaceWalker(walker, OnDriveway(new Vector3(0f, 0f, z)));
                    Require((bool)Call(walk, "Interact"), name + " opens its cargo closure from outside: " + Read(walk, "feedback"));
                    IEnumerator cargoOpen = Wait(() => (bool)Call(walk, "IsPanelOpen", cargoAccess), name + " cargo opens");
                    while (cargoOpen.MoveNext()) yield return null;
                    if (savePictures) CaptureVehicle(driver.transform, size, cargo != "FrontTrunk", Path.Combine(captureDirectory, name + ".png"));
                    Require((bool)Call(walk, "ToggleNearbyPanel"), name + " accepts closing its cargo closure.");
                    IEnumerator cargoClosed = Wait(() => (bool)Call(walk, "Closed", cargoAccess), name + " cargo closes");
                    while (cargoClosed.MoveNext()) yield return null;
                }
                else
                {
                    PlaceWalker(walker, OnDriveway(new Vector3(0f, 0f, -size.z * .5f - 1.5f)));
                    Require(!(bool)Call(walk, "ToggleNearbyPanel"), "Buggy has no cargo closure at its engine cover.");
                    if (savePictures) CaptureVehicle(driver.transform, size, false, Path.Combine(captureDirectory, name + ".png"));
                }

                for (int index = 1; index < seats; index++)
                {
                    int slot = index;
                    object access = Enum.ToObject(accessType, slot);
                    bool right = slot == 1 || slot == 3;
                    float station = (float)Call(profile, "DoorStation", access);
                    PlaceWalker(walker, BesideSeat(access, slot));
                    Require((bool)Call(walk, "Interact"), $"{name} accepts entry at {access}: {Read(walk, "feedback")}.");
                    IEnumerator sit = Wait(() => (bool)Read(walk, "IsPassenger"), name + " sits at " + access);
                    while (sit.MoveNext()) yield return null;
                    Require(Equals(Read(walk, "activeSeat"), access) && body.isKinematic && !walker.gameObject.activeSelf,
                        name + " puts the player in the selected passenger seat and holds the vehicle.");
                    var avatar = (RoadsterDriverAvatar)Read(driver, "driverAvatar");
                    var offset = (Vector3)Call(profile, "SeatOffset", access);
                    Require((avatar.transform.localPosition - offset).sqrMagnitude < .0001f,
                        name + " moves the actual avatar to " + access);
                    var passengerCamera = (Camera)Read(camera, "driveCamera");
                    Vector3 eyeOffset = (Vector3)Call(profile, "PassengerEyeOffset", access);
                    Vector3 eye = driver.transform.TransformPoint(RoadsterDriverAvatar.DriverEyeLocalPosition + eyeOffset +
                        (Vector3)Read(profile, "CabinPosition") + (Vector3)Read(profile, "EyeAdjustment"));
                    IEnumerator eyeReady = Wait(() => (bool)Read(camera, "IsCockpitView") &&
                        (passengerCamera.transform.position - eye).sqrMagnitude < .015f, name + " moves the camera to " + access);
                    while (eyeReady.MoveNext()) yield return null;
                    if (savePictures && (i == 0 && slot == 1 || i == 2 && slot == 3))
                        CapturePassenger(passengerCamera, Path.Combine(captureDirectory, name + " - " + access + ".png"));
                    Require((bool)Call(walk, "Interact"), name + " allows leaving through " + access);
                    IEnumerator outAgain = Wait(() => Read(walk, "phase").ToString() == "Walking", name + " exits from " + access);
                    while (outAgain.MoveNext()) yield return null;
                    Vector3 outside = driver.transform.InverseTransformPoint(walker.transform.position);
                    Require((right ? outside.x > 0f : outside.x < 0f) && Mathf.Abs(outside.z - station) < .64f,
                        name + " exits on the assigned side and row of " + access);
                }

                PlaceWalker(walker, exitPoint);
                Require((bool)Call(walk, "Interact"), $"{name} must allow re-entry from beside the driver door: {Read(walk, "feedback")}. " +
                    (i < 2 ? roadsterDoor.MechanismDiagnostics : (string)Read(Read(walk, "offroadDoor"), "LastIssue")));
                IEnumerator enter = Wait(() => !(bool)Read(walk, "IsOutside"), name + " re-entry completes");
                while (enter.MoveNext()) yield return null;
                Require(!driver.IsShowcaseParked && !body.isKinematic && !walker.gameObject.activeSelf && Read(traffic, "footPlayer") == null,
                    name + " must return control to the car with the walking body hidden.");
                Results.Add($"PASS: {name} independent doors, {seats} seats with same-door exit, {cargo}, driver controls restored.");

                Vector3 OnDriveway(Vector3 local)
                {
                    Vector3 position = driver.transform.TransformPoint(local);
                    position.y = exitPoint.y;
                    return position;
                }

                Vector3 BesideSeat(object access, int seat)
                {
                    float x = (size.x * .5f + (i == 3 ? 2.04f : 1.91f)) * (seat == 1 || seat == 3 ? 1f : -1f);
                    return OnDriveway(new Vector3(x, 0f, (float)Call(profile, "DoorStation", access)));
                }
            }

            Object.Destroy(pad);
            Object.Destroy(padMaterial);
            customizer.ApplyCarModel(0);
            game.StartMode(AuroraPlayMode.FreeRoam);
            for (int i = 0; i < 12; i++) yield return null;
            Require((bool)Call(walk, "Interact"), "The real bay-side spawn should offer a usable exit: " + Read(walk, "feedback"));
            IEnumerator town = Wait(() => Read(walk, "phase").ToString() == "Walking", "real bay-side exit completes");
            while (town.MoveNext()) yield return null;
            AuroraSettingsOverlay.Open();
            Require(Time.timeScale == 0f, "The settings modal must pause walking.");
            AuroraSettingsOverlay.Close();
            game.OpenLobby();
            Require(!(bool)Read(walk, "IsOutside") && Read(traffic, "footPlayer") == null,
                "Returning to the lobby must clear the pedestrian state.");
            Results.Add("PASS: actual bay-side exit, settings pause and return to lobby.");
            if (savePictures) Results.Add("Vehicle screenshots: " + captureDirectory);
        }

        private static void CaptureVehicle(Transform car, Vector3 size, bool rear, string path)
        {
            var host = new GameObject("Access audit photo camera");
            var lens = host.AddComponent<Camera>();
            lens.enabled = false;
            lens.clearFlags = CameraClearFlags.Skybox;
            lens.nearClipPlane = .05f;
            lens.farClipPlane = 85f;
            lens.fieldOfView = rear ? 41f : 36f;
            Vector3 focus = car.TransformPoint(new Vector3(0f, size.y * .48f, 0f));
            Vector3 eye = car.TransformPoint(new Vector3(-size.z * 1.29f, size.y + 1.65f, (rear ? -1f : 1f) * size.z * 1.12f));
            host.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye));
            SavePhoto(lens, path);
        }

        private static void CapturePassenger(Camera source, string path)
        {
            var host = new GameObject("Access audit passenger camera");
            var lens = host.AddComponent<Camera>();
            lens.CopyFrom(source);
            lens.enabled = false;
            host.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            SavePhoto(lens, path);
        }

        private static void SavePhoto(Camera lens, string path)
        {
            RenderTexture target = RenderTexture.GetTemporary(1100, 680, 24, RenderTextureFormat.ARGB32);
            RenderTexture old = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                lens.targetTexture = target;
                lens.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, target.width, target.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                lens.targetTexture = null;
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
                Object.Destroy(lens.gameObject);
            }
        }

        private static void PlaceWalker(CharacterController walker, Vector3 position)
        {
            walker.enabled = false;
            walker.transform.position = position;
            walker.enabled = true;
            Physics.SyncTransforms();
        }

        private static GameObject Box(string name, Vector3 center, Vector3 scale)
        {
            GameObject item = GameObject.CreatePrimitive(PrimitiveType.Cube);
            item.name = name;
            item.transform.position = center;
            item.transform.localScale = scale;
            Physics.SyncTransforms();
            return item;
        }

        private static IEnumerator Wait(Func<bool> ready, string title)
        {
            double timeout = EditorApplication.timeSinceStartup + 12d;
            while (!ready())
            {
                if (EditorApplication.timeSinceStartup > timeout) throw new TimeoutException(title);
                yield return null;
            }
        }

        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Members).Invoke(target, args);

        private static object Read(object target, string name)
        {
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, Members);
            return property != null ? property.GetValue(target) : type.GetField(name, Members).GetValue(target);
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static void Finish(bool result)
        {
            succeeded = result;
            waitingForExit = true;
            EditorApplication.ExitPlaymode();
        }

        private static void Complete()
        {
            EditorApplication.update -= Tick;
            EditorSettings.enterPlayModeOptionsEnabled = oldReload;
            EditorSettings.enterPlayModeOptions = oldOptions;
            Results.Add(succeeded ? "Outcome: PASS" : "Outcome: FAIL");
            File.WriteAllLines(Path.Combine(Application.dataPath, "..", "AuroraWalkaroundRegression.txt"), Results);
            EditorApplication.Exit(succeeded ? 0 : 1);
        }
    }
}
#endif
