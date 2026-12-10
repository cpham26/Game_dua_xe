using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    public sealed class AuroraBusStop : MonoBehaviour
    {
        public bool depot;
        public int firstLine;
        public string stopName;
        public string servedLines;
        private readonly List<AuroraBusPassenger> queue = new List<AuroraBusPassenger>(3);
        private float nextCheck, nextArrival;
        private int sequence;
        private Camera view;
        private static Material lettering;
        internal static void SetWorldLettering(TextMesh text)
        {
            var renderer=text.GetComponent<MeshRenderer>();
            if (!lettering)
            {
                var shader=Resources.Load<Shader>("Shaders/AuroraTransitText");
                if(!shader) return;
                lettering=new Material(shader){hideFlags=HideFlags.DontSave};
            }
            lettering.mainTexture=text.font ? text.font.material.mainTexture : renderer.sharedMaterial.mainTexture;
            renderer.sharedMaterial=lettering;
        }

        private void Start()
        {
            if(depot) return;
            var front=GetComponentInChildren<TextMesh>();
            if(!front) return;
            SetWorldLettering(front);
            var back=Instantiate(front,transform);
            back.transform.SetPositionAndRotation(front.transform.position+transform.right*.13f,
                front.transform.rotation*Quaternion.Euler(0,180,0));
        }
        internal static bool OnDuty => !AuroraGameSettings.HasInstance ||
            (AuroraGameSettings.Instance.TimeOfDayHours >= 5f && AuroraGameSettings.Instance.TimeOfDayHours < 22f);

        private void Update()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + 1.3f;
            if (!view) view = Camera.main;
            bool near = view && (view.transform.position - transform.position).sqrMagnitude < 180f * 180f;
            if (near && OnDuty) FillQueue();
            else if (!near || !OnDuty)
            {
                foreach (var p in queue) if (p) Destroy(p.gameObject);
                queue.Clear();
            }
        }

        internal void FillQueue()
        {
            if (!OnDuty) return;
            int count = 1 + (AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance.PedestrianDensity : 1);
            while (queue.Count > count)
            {
                int last = queue.Count - 1;
                Destroy(queue[last].gameObject);
                queue.RemoveAt(last);
            }
            if (Time.time < nextArrival) return;
            var pool = AuroraStreetTraffic.Current?.SharedPeoplePool;
            if (pool == null || pool.Count == 0) return;
            for (int i = queue.Count; i < count; i++)
            {
                int id = sequence++;
                var holder = new GameObject("Khách chờ · " + stopName).transform;
                holder.SetParent(transform, false);
                holder.localPosition = new Vector3(0, 0, (i - 1) * .82f);
                holder.rotation = Quaternion.LookRotation(-transform.right);
                var visual = Instantiate(pool[(firstLine + id) % pool.Count], holder, false);
                var passenger = holder.gameObject.AddComponent<AuroraBusPassenger>();
                passenger.Bind(visual.transform, id + firstLine);
                queue.Add(passenger);
            }
        }

        internal AuroraBusPassenger Take()
        {
            if (queue.Count == 0) return null;
            var p = queue[0];
            p.LeaveQueue();
            queue.RemoveAt(0);
            for (int i = 0; i < queue.Count; i++)
                queue[i].QueueAt(transform.TransformPoint(new Vector3(0, 0, (i - 1) * .82f)), -transform.right);
            nextArrival = Time.time + 32f;
            return p;
        }
    }
}
