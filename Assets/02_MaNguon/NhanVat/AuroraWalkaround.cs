using System;
using TeslaRoadster.Vehicle;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraWalkaround
    {
        private enum Phase { Driving, Passenger, OpeningToExit, Exiting, Walking, OpeningToEnter, Entering, Closing }

        internal const float FootRadius = .29f;
        private const float FootHeight = 1.75f;
        private const float WalkSpeed = 2.05f;
        private const float RunSpeed = 5.2f;
        private const float MaxExitSpeed = 3.5f;
        private const float DoorTimeout = 1.75f;
        private const float StepTime = .57f;

        private readonly RoadsterIslandDrive driver;
        private readonly AuroraStreetTraffic traffic;
        private readonly RoadsterColorCustomizer customizer;
        private readonly AuroraOffroadDoor offroadDoor = new AuroraOffroadDoor();
        private readonly RaycastHit[] hits = new RaycastHit[32];
        private readonly Collider[] overlaps = new Collider[24];
        private CharacterController walker;
        private AuroraTravellerVisuals visuals;
        private AuroraFootstepEffects footEffects;
        private RoadsterDoor roadsterDoor;
        private Phase phase;
        private AuroraAccessPoint activeSeat;
        private int walkingModel = -1;
        private Vector3 movement, exitPosition, stepOrigin, stepTarget;
        private Quaternion stepStartRotation, stepEndRotation;
        private Vector2 lastMouse;
        private float yaw, pitch, verticalSpeed, elapsed, feedbackUntil;
        private string feedback;
        private bool snapCamera;
        private bool hasLastMouse;
        private bool wasGrounded = true;
        private int lastFootstepHalfCycle = -1;

        internal AuroraWalkaround(RoadsterIslandDrive driver, AuroraStreetTraffic traffic)
        {
            this.driver = driver;
            this.traffic = traffic;
            if (driver != null && driver.TryGetComponent(out customizer))
                customizer.BodyShellRestored += HandleBodyShellRestored;
        }

        private void HandleBodyShellRestored()
        {
            offroadDoor.Reset();
            if (driver != null && driver.VehicleModel.OffRoad)
                roadsterDoor = null;
        }

        internal bool IsOutside => phase != Phase.Driving && phase != Phase.Passenger;
        internal bool IsPassenger => phase == Phase.Passenger;
        internal Vector3 PassengerCameraOffset => IsPassenger ? driver.VehicleModel.PassengerEyeOffset(activeSeat) : Vector3.zero;
        internal string PassengerSeatLabel => IsPassenger ? driver.VehicleModel.AccessName(activeSeat) : null;
        internal bool CanLeave => !IsOutside && (IsPassenger || !driver.IsShowcaseParked) && !driver.RecoveryBlocked && driver.SpeedKmh <= MaxExitSpeed;
        internal Transform Focus => walker != null && walker.gameObject.activeSelf ? walker.transform : driver.transform;
        internal string Prompt => Time.unscaledTime < feedbackUntil ? feedback : phase switch
        {
            Phase.Driving or Phase.Passenger => CanLeave ? "Xuống xe" : null,
            Phase.Walking => NearbyPrompt(),
            _ => null
        };
        internal bool IsActionPrompt => Time.unscaledTime >= feedbackUntil && (!IsOutside || phase == Phase.Walking);

        private string NearbyPrompt()
        {
            if (!TryNearbyAccess(out AuroraAccessPoint access)) return null;
            string name = driver.VehicleModel.AccessName(access);
            if (access == AuroraAccessPoint.Cargo) return (WantsOpen(access) ? "Đóng " : "Mở ") + name;
            return "Vào " + name + "  ·  G: Cửa";
        }

        internal bool Interact()
        {
            if (!IsOutside)
            {
                if (!CanLeave || Vector3.Dot(driver.transform.up, Vector3.up) < .82f)
                    return Reject("Dừng xe ở chỗ bằng phẳng để xuống");
                if (!FindExit(out exitPosition)) return Reject("Cần thêm chỗ trống bên cửa xe");
                if (!EnsureWalker()) return Reject("Chưa tải được nhân vật");
                if (!OpenPanel(activeSeat)) return Reject("Cửa xe bị chặn");
                driver.SetShowcaseParked(true);
                yaw = driver.transform.eulerAngles.y;
                pitch = 14f;
                lastMouse = Input.mousePosition;
                hasLastMouse = false;
                snapCamera = true;
                return Begin(Phase.OpeningToExit);
            }
            if (phase != Phase.Walking) return false;
            if (!TryNearbyAccess(out AuroraAccessPoint access)) return Reject("Đến gần cửa hoặc cốp xe");
            if (access == AuroraAccessPoint.Cargo) return TogglePanel(access);
            if (!ClearStepPath(walker.transform.position, access)) return Reject("Lối vào ghế bị chặn");
            if (!OpenPanel(access)) return Reject("Lùi khỏi cửa rồi thử lại");
            activeSeat = access;
            movement = Vector3.zero;
            return Begin(Phase.OpeningToEnter);
        }

        internal bool ToggleNearbyPanel() => phase == Phase.Walking && TryNearbyAccess(out AuroraAccessPoint access) && TogglePanel(access);

        private bool TogglePanel(AuroraAccessPoint access)
        {
            if (WantsOpen(access)) ClosePanel(access);
            else if (!OpenPanel(access)) return Reject("Cần chừa chỗ cho cửa hoặc nắp cốp");
            feedbackUntil = 0f;
            return true;
        }

        private bool Begin(Phase next)
        {
            phase = next;
            elapsed = 0f;
            feedbackUntil = 0f;
            return true;
        }

        private bool Reject(string message)
        {
            feedback = message;
            feedbackUntil = Time.unscaledTime + 2.1f;
            return false;
        }

        internal void Tick(float dt, float sensitivity)
        {
            Vector2 mouse = Input.mousePosition;
            bool freeLook = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance.WalkFreeMouseLook;
            if (Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1))
                Look(Vector2.ClampMagnitude(mouse - lastMouse, 65f) * (sensitivity * .21f));
            else if (freeLook && hasLastMouse && Application.isFocused && !Input.GetMouseButton(0) &&
                mouse.x >= 0f && mouse.x <= Screen.width && mouse.y >= 0f && mouse.y <= Screen.height)
                Look(Vector2.ClampMagnitude(mouse - lastMouse, 65f) * (sensitivity * .21f));
            lastMouse = mouse;
            hasLastMouse = true;
            bool Key(KeyCode primary, KeyCode alternate) => Input.GetKey(primary) || Input.GetKey(alternate);
            var input = new Vector2((Key(KeyCode.D, KeyCode.RightArrow) ? 1f : 0f) - (Key(KeyCode.A, KeyCode.LeftArrow) ? 1f : 0f),
                (Key(KeyCode.W, KeyCode.UpArrow) ? 1f : 0f) - (Key(KeyCode.S, KeyCode.DownArrow) ? 1f : 0f));
            Step(dt, input, Key(KeyCode.LeftShift, KeyCode.RightShift), Input.GetKeyDown(KeyCode.Space));
        }

        internal void Look(Vector2 delta)
        {
            yaw = Mathf.Repeat(yaw + delta.x, 360f);
            pitch = Mathf.Clamp(pitch - delta.y, -16f, 54f);
        }

        internal void Step(float dt, Vector2 input, bool sprint, bool jump)
        {
            if (!IsOutside || dt <= 0f) return;
            offroadDoor.Step(dt);
            elapsed += dt;
            switch (phase)
            {
                case Phase.OpeningToExit:
                    if (DoorOpen)
                    {
                        if (FindExit(out exitPosition)) StartStep(SeatPosition(), exitPosition, Phase.Exiting);
                        else AbortExit();
                    }
                    else if (elapsed >= DoorTimeout) AbortExit();
                    break;
                case Phase.Exiting:
                    if (WalkStep(dt))
                    {
                        walker.enabled = true;
                        traffic?.SetFootPlayer(walker);
                        wasGrounded = true;
                        lastFootstepHalfCycle = -1;
                        CloseDoor();
                        Begin(Phase.Walking);
                    }
                    break;
                case Phase.Walking:
                    Move(dt, input, sprint, jump);
                    break;
                case Phase.OpeningToEnter:
                    if (DoorOpen && ClearStepPath(walker.transform.position, activeSeat))
                        StartStep(walker.transform.position, SeatPosition(), Phase.Entering);
                    else if (elapsed >= DoorTimeout)
                    {
                        CloseDoor();
                        Begin(Phase.Walking);
                        Reject("Lối vào xe bị chặn");
                    }
                    break;
                case Phase.Entering:
                    if (WalkStep(dt))
                    {
                        HideWalker();
                        CloseAllPanels();
                        Begin(Phase.Closing);
                    }
                    break;
                case Phase.Closing:
                    if (AllPanelsClosed()) CompleteSeating();
                    else if (elapsed >= DoorTimeout)
                    {
                        if (UseRoadsterDoor) roadsterDoor.SnapClosed();
                        else offroadDoor.SnapClosedAll();
                        CompleteSeating();
                    }
                    break;
            }
        }

        private void AbortExit()
        {
            CloseAllPanels();
            Begin(Phase.Closing);
            Reject("Lối xuống xe bị chặn");
        }

        private bool EnsureWalker()
        {
            int index = driver.ActiveDriverIndex;
            if (walker != null && walkingModel == index) return true;
            DestroyWalker();
            GameObject model = AuroraDriverRoster.LoadModel(index);
            if (model == null) return false;
            var root = new GameObject("Aurora walking driver") { hideFlags = HideFlags.DontSave };
            if (driver.gameObject.scene.IsValid() && root.scene != driver.gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, driver.gameObject.scene);
            root.SetActive(false);
            walker = root.AddComponent<CharacterController>();
            walker.radius = FootRadius;
            walker.height = FootHeight;
            walker.center = Vector3.up * (FootHeight * .5f);
            walker.skinWidth = .035f;
            walker.stepOffset = .35f;
            walker.slopeLimit = 46f;
            walker.minMoveDistance = 0f;
            var avatar = Object.Instantiate(model, walker.transform, false);
            root.transform.rotation = Quaternion.identity;
            // Bind in the neutral orientation so the gait stays symmetric at any world heading.
            root.SetActive(true);
            visuals = new AuroraTravellerVisuals(walker.transform, avatar.transform, walking: true);
            footEffects = new AuroraFootstepEffects(walker.transform);
            visuals.BindDoorPose(walker.transform);
            root.SetActive(false);
            walkingModel = index;
            return true;
        }

        private Vector3 SeatPosition()
        {
            AuroraPlayerCar model = driver.VehicleModel;
            return driver.transform.TransformPoint(new Vector3(RoadsterDriverAvatar.SeatCenterX,
                .15f + model.CabinPosition.y, model.FrontAxle * .04f) + model.SeatOffset(activeSeat));
        }

        private void StartStep(Vector3 from, Vector3 to, Phase next)
        {
            traffic?.SetFootPlayer(null);
            walker.enabled = false;
            Quaternion vehicleHeading = Quaternion.Euler(0f, driver.transform.eulerAngles.y, 0f);
            Vector3 flatStep = Vector3.ProjectOnPlane(to - from, Vector3.up);
            Quaternion acrossDoor = flatStep.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(flatStep)
                : vehicleHeading;
            stepStartRotation = next == Phase.Exiting ? vehicleHeading : acrossDoor;
            stepEndRotation = next == Phase.Exiting ? acrossDoor : vehicleHeading;
            walker.transform.SetPositionAndRotation(from, stepStartRotation);
            walker.gameObject.SetActive(true);
            driver.SetDriverSeated(false);
            visuals.ApplyDoorCrouch(next == Phase.Exiting ? 1f : 0f);
            stepOrigin = from;
            stepTarget = to;
            Begin(next);
        }

        private bool WalkStep(float dt)
        {
            float t = Mathf.Clamp01(elapsed / StepTime);
            Vector3 prev = walker.transform.position;
            Vector3 position = Vector3.Lerp(stepOrigin, stepTarget, Mathf.SmoothStep(0f, 1f, t));
            position.y += Mathf.Sin(t * Mathf.PI) * (driver.VehicleModel.OffRoad ? .19f : .12f);
            walker.transform.SetPositionAndRotation(position, Quaternion.Slerp(stepStartRotation, stepEndRotation, t));
            visuals.Step(Vector3.Distance(prev, position), WalkSpeed, dt, 0f);
            float distanceFromSeat = phase == Phase.Exiting ? t : 1f - t;
            visuals.ApplyDoorCrouch(1f - Mathf.SmoothStep(0f, 1f, distanceFromSeat / .79f));
            return t >= 1f;
        }

        private void Move(float dt, Vector2 input, bool sprint, bool jump)
        {
            input = Vector2.ClampMagnitude(input, 1f);
            Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 desired = heading * new Vector3(input.x, 0f, input.y) * (sprint ? RunSpeed : WalkSpeed);
            movement = Vector3.MoveTowards(movement, desired, (desired.sqrMagnitude > 0f ? 14f : 20f) * dt);
            if (movement.sqrMagnitude > .025f)
                walker.transform.rotation = Quaternion.RotateTowards(walker.transform.rotation, Quaternion.LookRotation(movement), dt * 670f);

            if (walker.isGrounded && verticalSpeed <= 0f) verticalSpeed = jump ? 5.2f : -2.2f;
            float preMoveVerticalSpeed = verticalSpeed;
            verticalSpeed = Mathf.Max(-28f, verticalSpeed - 22f * dt);
            Vector3 before = walker.transform.position;
            CollisionFlags flags = walker.Move((movement + Vector3.up * verticalSpeed) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalSpeed > 0f) verticalSpeed = 0f;
            bool groundedNow = walker.isGrounded;
            float stride = Vector3.ProjectOnPlane(walker.transform.position - before, Vector3.up).magnitude;
            bool landed = !wasGrounded && groundedNow && preMoveVerticalSpeed < -2.4f;
            if (landed) visuals.NotifyLanding(-preMoveVerticalSpeed);
            visuals.SetVerticalMotion(verticalSpeed);
            visuals.StepHumanGrounded(stride, stride / dt, dt, detailedContacts: true, grounded: groundedNow);

            if (landed)
            {
                bool heavy = sprint || preMoveVerticalSpeed < -6.5f;
                EmitFootstep(0, heavy, true);
                EmitFootstep(1, heavy, false);
                lastFootstepHalfCycle = visuals.FootfallIndex;
            }
            else if (groundedNow && stride > .001f)
            {
                int halfCycle = visuals.FootfallIndex;
                if (halfCycle != lastFootstepHalfCycle)
                {
                    lastFootstepHalfCycle = halfCycle;
                    EmitFootstep(halfCycle & 1, sprint, true);
                }
            }
            wasGrounded = groundedNow;

            if (walker.transform.position.y < -7f)
            {
                walker.enabled = false;
                walker.transform.position = exitPosition;
                walker.enabled = true;
                movement = Vector3.zero;
                verticalSpeed = 0f;
                wasGrounded = true;
                lastFootstepHalfCycle = -1;
                snapCamera = true;
            }
        }

        private bool IsOnLooseGround()
        {
            if (walker == null) return false;
            int count = Physics.RaycastNonAlloc(walker.transform.position + Vector3.up * .25f, Vector3.down, hits, .70f,
                ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            Collider ground = null;
            for (int i = 0; i < count; i++)
            {
                Collider col = hits[i].collider;
                if (Owned(col) || hits[i].distance >= best) continue;
                best = hits[i].distance;
                ground = col;
            }
            if (ground == null) return false;
            if (ground is TerrainCollider) return true;
            string name = ground.name;
            return name.IndexOf("Dirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Sand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Gravel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Beach", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Pass", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void EmitFootstep(int side, bool heavy, bool playAudio)
        {
            bool loose = IsOnLooseGround();
            if (playAudio) AuroraAudioSystem.Current?.PlayFootstep(walker.transform.position, loose, heavy);
            if (footEffects == null || (AuroraGameSettings.HasInstance && !AuroraGameSettings.Instance.FootstepEffects)) return;
            Vector3 foot = visuals.FootPosition(side);
            int count = Physics.RaycastNonAlloc(foot + Vector3.up * .28f, Vector3.down, hits, .65f, ~0, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return;
            float nearest = float.PositiveInfinity;
            Vector3 point = default, normal = Vector3.up;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (Owned(hit.collider) || hit.normal.y < .65f || hit.distance >= nearest) continue;
                nearest = hit.distance;
                point = hit.point;
                normal = hit.normal;
            }
            if (!float.IsPositiveInfinity(nearest))
                footEffects.Emit(point, normal, loose, AuroraEnvironmentController.Current != null ? AuroraEnvironmentController.Current.SurfaceWetness : 0f, heavy);
        }

        private bool TryNearbyAccess(out AuroraAccessPoint access)
        {
            access = AuroraAccessPoint.Driver;
            if (walker == null) return false;
            Vector3 local = driver.transform.InverseTransformPoint(walker.transform.position);
            AuroraPlayerCar model = driver.VehicleModel;
            if (Mathf.Abs(local.y) > 1.35f) return false;
            float end = model.Size.z * .5f;
            float halfWidth = model.Size.x * .5f;
            if (model.Cargo != AuroraCargoKind.None && Mathf.Abs(local.x) <= halfWidth + .30f)
            {
                float cargoDistance = (model.Cargo == AuroraCargoKind.FrontTrunk ? local.z : -local.z) - end;
                if (cargoDistance >= -.16f && cargoDistance <= 2.4f)
                {
                    access = AuroraAccessPoint.Cargo;
                    return true;
                }
            }
            float x = Mathf.Abs(local.x);
            if (x < halfWidth * .64f || x > halfWidth + 2.9f) return false;
            bool rear = model.SeatCount == 4 && Mathf.Abs(local.z - model.DoorStation(AuroraAccessPoint.RearLeft)) <
                Mathf.Abs(local.z - model.DoorStation(AuroraAccessPoint.Driver));
            access = rear ? (local.x > 0f ? AuroraAccessPoint.RearRight : AuroraAccessPoint.RearLeft) :
                (local.x > 0f ? AuroraAccessPoint.FrontPassenger : AuroraAccessPoint.Driver);
            return Mathf.Abs(local.z - model.DoorStation(access)) <= (model.SeatCount == 4 ? 1.15f : 1.72f);
        }

        private bool FindExit(out Vector3 position)
        {
            float side = driver.VehicleModel.Size.x * .5f;
            float doorClearance = driver.VehicleModel.Asset == "Buggy" ? 1.97f : 1.86f;
            for (int i = 0; i < 3; i++)
            {
                float offset = i == 0 ? 0f : i == 1 ? -.45f : .45f;
                float fore = driver.VehicleModel.DoorStation(activeSeat) + offset;
                Vector3 sample = driver.transform.TransformPoint(new Vector3(AccessSide(activeSeat) * (side + doorClearance), 0f, fore));
                Vector3 origin = sample + Vector3.up * 1.35f;
                int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, 2.95f, ~0, QueryTriggerInteraction.Ignore);
                if (count == hits.Length) continue;
                float best = float.PositiveInfinity;
                Vector3 candidate = default;
                for (int h = 0; h < count; h++)
                {
                    RaycastHit hit = hits[h];
                    if (Owned(hit.collider) || hit.collider.attachedRigidbody != null || hit.distance >= best || hit.normal.y < .65f) continue;
                    candidate = hit.point + Vector3.up * .055f;
                    best = hit.distance;
                }
                if (float.IsPositiveInfinity(best) || !RoomForWalker(candidate) || !ClearStepPath(candidate, activeSeat)) continue;
                position = candidate;
                return true;
            }
            position = default;
            return false;
        }

        private bool RoomForWalker(Vector3 feet)
        {
            int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * FootRadius,
                feet + Vector3.up * (FootHeight - FootRadius), FootRadius, overlaps, ~0, QueryTriggerInteraction.Ignore);
            if (count == overlaps.Length) return false;
            for (int i = 0; i < count; i++) if (!Owned(overlaps[i])) return false;
            return true;
        }

        private static float AccessSide(AuroraAccessPoint access) =>
            access == AuroraAccessPoint.FrontPassenger || access == AuroraAccessPoint.RearRight ? 1f : -1f;

        private bool ClearStepPath(Vector3 feet, AuroraAccessPoint access)
        {
            Vector3 local = driver.transform.InverseTransformPoint(feet);
            local.x = AccessSide(access) * (driver.VehicleModel.Size.x * .5f + .35f);
            local.z = driver.VehicleModel.DoorStation(access);
            Vector3 side = driver.transform.TransformPoint(local);
            Vector3 direction = side - feet;
            float length = direction.magnitude;
            if (length <= .05f) return true;
            int count = Physics.SphereCastNonAlloc(feet + Vector3.up * .9f, .25f, direction / length,
                hits, length, ~0, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            for (int i = 0; i < count; i++) if (!Owned(hits[i].collider)) return false;
            return true;
        }

        private bool Owned(Collider collider) => collider == null || collider.transform.IsChildOf(driver.transform) ||
            (walker != null && collider.transform.IsChildOf(walker.transform));

        private bool UseRoadsterDoor => driver != null && !driver.VehicleModel.OffRoad && roadsterDoor != null;

        private bool OpenPanel(AuroraAccessPoint access)
        {
            bool wasOpen = WantsOpen(access);
            bool opened;
            if (driver.VehicleModel.OffRoad)
            {
                roadsterDoor = null;
                opened = offroadDoor.TryOpen(driver, access);
            }
            else
            {
                if (roadsterDoor == null && !driver.TryGetComponent(out roadsterDoor))
                    roadsterDoor = driver.gameObject.AddComponent<RoadsterDoor>();
                roadsterDoor.enabled = true;
                opened = access switch
                {
                    AuroraAccessPoint.Driver => roadsterDoor.TryOpen(),
                    AuroraAccessPoint.FrontPassenger => roadsterDoor.TryOpenPassenger(),
                    AuroraAccessPoint.Cargo => roadsterDoor.TryOpenCargo(),
                    _ => false
                };
            }
            if (opened && !wasOpen)
                AuroraAudioSystem.Current?.PlayDoorLatch(driver.transform.position, opening: true);
            return opened;
        }

        private bool WantsOpen(AuroraAccessPoint access) => UseRoadsterDoor ? roadsterDoor.WantsOpen(access) : offroadDoor.WantsOpen(access);
        private bool DoorOpen => IsPanelOpen(activeSeat);
        private bool IsPanelOpen(AuroraAccessPoint access) => !UseRoadsterDoor ? offroadDoor.IsOpen(access) : access switch
        {
            AuroraAccessPoint.Driver => roadsterDoor.IsOpen,
            AuroraAccessPoint.FrontPassenger => roadsterDoor.IsPassengerOpen,
            AuroraAccessPoint.Cargo => roadsterDoor.IsCargoOpen,
            _ => false
        };
        private bool DoorClosed => Closed(activeSeat);

        private bool Closed(AuroraAccessPoint access) => !UseRoadsterDoor ? offroadDoor.IsClosed(access) : access switch
        {
            AuroraAccessPoint.Driver => roadsterDoor.IsClosed,
            AuroraAccessPoint.FrontPassenger => roadsterDoor.IsPassengerClosed,
            AuroraAccessPoint.Cargo => roadsterDoor.IsCargoClosed,
            _ => true
        };

        private bool AllPanelsClosed()
        {
            for (int i = 0; i < driver.VehicleModel.SeatCount; i++)
                if (!Closed((AuroraAccessPoint)i)) return false;
            return Closed(AuroraAccessPoint.Cargo);
        }

        private void CloseDoor() => ClosePanel(activeSeat);

        private void ClosePanel(AuroraAccessPoint access)
        {
            bool wasOpen = WantsOpen(access) || !Closed(access);
            if (!UseRoadsterDoor) offroadDoor.Close(access);
            else if (access == AuroraAccessPoint.Driver) roadsterDoor.Close();
            else if (access == AuroraAccessPoint.FrontPassenger) roadsterDoor.ClosePassenger();
            else if (access == AuroraAccessPoint.Cargo) roadsterDoor.CloseCargo();
            if (wasOpen && driver != null)
                AuroraAudioSystem.Current?.PlayDoorLatch(driver.transform.position, opening: false);
        }

        private void CloseAllPanels()
        {
            bool anyOpen = !AllPanelsClosed();
            if (!UseRoadsterDoor) offroadDoor.CloseAll();
            else
            {
                roadsterDoor.Close();
                roadsterDoor.ClosePassenger();
                roadsterDoor.CloseCargo();
            }
            if (anyOpen && driver != null)
                AuroraAudioSystem.Current?.PlayDoorLatch(driver.transform.position, opening: false);
        }

        internal void Follow(Camera camera)
        {
            bool visibleWalker = walker != null && walker.gameObject.activeSelf;
            Vector3 focus = visibleWalker ? walker.transform.position + Vector3.up * 1.47f :
                driver.transform.position + driver.transform.up * 1.2f;
            Quaternion heading = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 offset = heading * (Vector3.back * 4.15f + Vector3.right * .48f);
            float distance = offset.magnitude;
            Vector3 direction = offset / distance;
            int count = Physics.SphereCastNonAlloc(focus, .23f, direction, hits, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!Owned(hits[i].collider) && hits[i].distance > .05f)
                    distance = Mathf.Min(distance, Mathf.Max(.35f, hits[i].distance - .10f));
            Vector3 goal = focus + direction * distance;
            Transform view = camera.transform;
            float blend = snapCamera ? 1f : 1f - Mathf.Exp(-16f * Time.deltaTime);
            Vector3 position = Vector3.Lerp(view.position, goal, blend);
            // Move inward immediately on obstruction and ease back once the path is clear.
            if (distance < offset.magnitude - .01f) position = goal;
            view.SetPositionAndRotation(position, Quaternion.LookRotation(focus + heading * Vector3.right * .19f - position));
            camera.fieldOfView = Mathf.Lerp(camera.fieldOfView, 63f, blend);
            snapCamera = false;
        }

        private void HideWalker()
        {
            traffic?.SetFootPlayer(null);
            footEffects?.Clear();
            if (walker != null)
            {
                walker.enabled = false;
                walker.gameObject.SetActive(false);
            }
            movement = Vector3.zero;
            verticalSpeed = 0f;
            wasGrounded = true;
            lastFootstepHalfCycle = -1;
        }

        internal void Reset(bool restoreDriving = false)
        {
            hasLastMouse = false;
            if (phase == Phase.Driving) return;
            HideWalker();
            offroadDoor.Reset();
            if (roadsterDoor != null) roadsterDoor.SnapClosed();
            roadsterDoor = null;
            activeSeat = AuroraAccessPoint.Driver;
            driver.SetOccupiedSeat(activeSeat);
            driver.SetDriverSeated(true);
            phase = Phase.Driving;
            if (restoreDriving && driver != null) driver.SetShowcaseParked(false);
        }

        private void CompleteSeating()
        {
            if (activeSeat == AuroraAccessPoint.Driver)
            {
                Reset(restoreDriving: true);
                return;
            }
            driver.SetOccupiedSeat(activeSeat);
            driver.SetDriverSeated(true);
            Begin(Phase.Passenger);
        }

        private void DestroyWalker()
        {
            footEffects?.Dispose();
            footEffects = null;
            visuals?.Dispose();
            visuals = null;
            if (walker != null)
            {
                walker.gameObject.SetActive(false);
                Object.Destroy(walker.gameObject);
            }
            walker = null;
        }

        internal void Dispose()
        {
            if (customizer != null) customizer.BodyShellRestored -= HandleBodyShellRestored;
            Reset(restoreDriving: true);
            DestroyWalker();
        }
    }
}
