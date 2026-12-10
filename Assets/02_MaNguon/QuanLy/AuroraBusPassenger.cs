using UnityEngine;

namespace TeslaRoadster.UI
{
    public sealed class AuroraBusPassenger : MonoBehaviour
    {
        private AuroraTravellerVisuals rig;
        private bool advanceQueue;
        private Vector3 waitingPoint, waitingDirection;
        internal void QueueAt(Vector3 p, Vector3 facing)
        {
            waitingPoint = p; waitingDirection = facing; advanceQueue = true;
        }
        internal void LeaveQueue() => advanceQueue = false;
        private void Update()
        {
            if (!advanceQueue || !Walk(waitingPoint, Time.deltaTime)) return;
            advanceQueue = false;
            transform.rotation = Quaternion.LookRotation(waitingDirection);
            Pose(HumanActivityMode.CheckPhone);
        }
        internal void Bind(Transform model, int seed)
        {
            rig = new AuroraTravellerVisuals(transform, model, true);
            rig.ApplyOutfitTint(seed);
            Pose(HumanActivityMode.CheckPhone);
        }

        internal void Pose(HumanActivityMode activity)
        {
            rig.SetHumanActivity(activity, false, activity == HumanActivityMode.CheckPhone, Time.time);
            rig.StepHuman(0, 0, .08f, false);
        }

        internal bool Walk(Vector3 goal, float dt)
        {
            Vector3 start = transform.position;
            Vector3 next = Vector3.MoveTowards(start, goal, 1.5f * dt);
            Vector3 delta = next - start;
            var horizontal = new Vector3(delta.x, 0, delta.z);
            if (horizontal.sqrMagnitude > .00001f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(horizontal), 360 * dt);
            transform.position = next;
            rig.SetHumanActivity(HumanActivityMode.Walk, false, false, Time.time);
            rig.StepHuman(delta.magnitude, delta.magnitude / Mathf.Max(.001f, dt), dt, false);
            return (goal - next).sqrMagnitude < .0001f;
        }

        private void OnDestroy() => rig?.Dispose();
    }
}
