using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraBusBoarding
    {
        private readonly Transform bus, frontDoor, rearDoor, sill;
        private readonly Vector3 frontClosed, rearClosed;
        private readonly List<AuroraBusPassenger> riders = new List<AuroraBusPassenger>(3);
        private readonly List<Transform> seats = new List<Transform>(3);
        private AuroraBusPassenger moving;
        private AuroraBusStop current;
        private int exits, entries, leg;
        private bool leaving, closing, parked;
        private bool returningToDepot;
        private float aperture, dwell;
        private readonly TextMesh headSign;
        private readonly string destination;
        internal void EndShift()
        {
            if (returningToDepot) return;
            returningToDepot = true;
            if (headSign) headSign.text = "VỀ BẾN";
        }
        internal bool CanPass(AuroraBusStop stop) => returningToDepot && !stop.depot &&
            current == null && !moving && riders.Count == 0;

        internal AuroraBusBoarding(Transform root, Transform visual, int line)
        {
            bus = root;
            Transform display = null;
            foreach (var t in visual.GetComponentsInChildren<Transform>())
            {
                if (t.name == "BusDoorFront") frontDoor = t;
                else if (t.name == "BusDoorRear") rearDoor = t;
                else if (t.name == "BusDoorSill") sill = t;
                else if (t.name == "BusHeadSign") display = t;
                else if (t.name.StartsWith("PassengerSeat", StringComparison.Ordinal)) seats.Add(t);
            }
            if (!sill || !frontDoor || !rearDoor || seats.Count == 0)
                throw new InvalidOperationException("Missing door or seats on Aurora bus " + line);
            frontClosed = frontDoor.localPosition;
            rearClosed = rearDoor.localPosition;
            destination = line switch { 1 => "A01  BẾN PHÀ", 2 => "A02  TÂY VỊNH", _ => "A03  SÂN BAY" };
            if (display)
            {
                headSign = new GameObject("Bảng đích đến").AddComponent<TextMesh>();
                headSign.transform.SetParent(bus, false);
                headSign.transform.SetPositionAndRotation(display.position, bus.rotation * Quaternion.Euler(0, 180, 0));
                headSign.anchor = TextAnchor.MiddleCenter; headSign.alignment = TextAlignment.Center;
                headSign.fontSize = 48; headSign.characterSize = .11f; headSign.text = destination;
                headSign.color = new Color(1, .76f, .21f);
                AuroraBusStop.SetWorldLettering(headSign);
                var renderer = headSign.GetComponent<Renderer>();
                float width = renderer.localBounds.size.x;
                if (width > .001f) headSign.transform.localScale = Vector3.one * Mathf.Min(1.8f / width, .16f / Mathf.Max(.01f, renderer.localBounds.size.y));
            }
        }

        internal bool Serve(AuroraBusStop stop, float dt)
        {
            if (current != stop)
            {
                current = stop;
                dwell = 0;
                closing = false;
                exits = riders.Count;
                entries = AuroraBusStop.OnDuty && !returningToDepot ? Mathf.Min(seats.Count, 3) : 0;
                if (entries > 0) stop.FillQueue();
            }
            dwell += dt;
            if (!AuroraBusStop.OnDuty) EndShift();
            bool parking = stop.depot && returningToDepot;
            if (returningToDepot) entries = 0;
            if (closing && parking)
            {
                parked = true;
                AnimateDoor(0, dt);
                if (!AuroraBusStop.OnDuty || aperture > 0 || dwell < 7f) return false;
                returningToDepot = false;
                if (headSign) headSign.text = destination;
                parking = false;
            }
            if (parked && !parking)
            {
                parked = false;
                closing = false;
                dwell = 0;
                entries = seats.Count;
                stop.FillQueue();
            }
            if (closing)
            {
                AnimateDoor(0, dt);
                if (aperture > .001f) return false;
                current = null;
                return true;
            }
            AnimateDoor(1, dt);
            if (aperture < .999f) return false;
            if (!moving)
            {
                if (exits > 0)
                {
                    exits--;
                    int last = riders.Count - 1;
                    moving = riders[last];
                    riders.RemoveAt(last);
                    leaving = true;
                }
                else if (entries > 0)
                {
                    moving = stop.Take();
                    entries = moving ? entries - 1 : 0;
                    leaving = false;
                }
                if (!moving)
                {
                    closing = dwell >= 3.5f;
                    return false;
                }
                leg = 0;
            }
            Vector3 threshold = sill.position;
            Vector3 aisle = threshold - bus.right * 1.22f + bus.up * .33f;
            Vector3 pavement = stop.transform.position - stop.transform.right * .70f;
            int seatIndex = riders.Count;
            Vector3 seat = seats[seatIndex].position - bus.up * .53f;
            Vector3 besideSeat = seat + bus.right * Vector3.Dot(aisle - seat, bus.right);
            Vector3 target;
            if (leaving)
                target = leg switch
                {
                    0 => besideSeat,
                    1 => aisle,
                    2 => threshold,
                    3 => pavement,
                    _ => stop.transform.position + stop.transform.forward * (3.5f + seatIndex * .7f)
                };
            else
                target = leg switch { 0 => pavement, 1 => threshold, 2 => aisle, 3 => besideSeat, _ => seat };
            if (!moving.Walk(target, dt) || ++leg < 5) return false;
            if (leaving)
            {
                moving.transform.SetParent(stop.transform, true);
                moving.Pose(HumanActivityMode.CheckPhone);
                UnityEngine.Object.Destroy(moving.gameObject, 10f);
            }
            else
            {
                moving.transform.SetParent(bus, true);
                moving.transform.rotation = bus.rotation;
                moving.Pose(HumanActivityMode.Sitting);
                riders.Add(moving);
            }
            moving = null;
            return false;
        }

        private void AnimateDoor(float target, float dt)
        {
            aperture = Mathf.MoveTowards(aperture, target, dt * 1.1f);
            float slide = Mathf.SmoothStep(0, 1, aperture) * .61f;
            Vector3 outward = bus.right * (.07f * Mathf.Clamp01(aperture * 4));
            frontDoor.localPosition = frontClosed + frontDoor.parent.InverseTransformVector(outward + bus.forward * slide);
            rearDoor.localPosition = rearClosed + rearDoor.parent.InverseTransformVector(outward - bus.forward * slide);
        }
    }
}
