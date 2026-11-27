using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraTravellerVisuals
    {
        private struct Joint
        {
            internal Transform bone;
            internal Quaternion rest;
            internal Vector3 axis;

            internal Joint(Transform part, Vector3 worldAxis, Quaternion neutral)
            {
                bone = part;
                rest = neutral;
                axis = part.parent.InverseTransformDirection(worldAxis);
            }

            internal void Rotate(float degrees)
            {
                if (bone != null) bone.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
            }
        }

        private readonly Joint[] wheels, legs, knees, arms;
        private readonly float[] wheelRadius;
        private float phase, activity;

        internal AuroraTravellerVisuals(Transform root, Transform model, bool walking)
        {
            var transforms = model.GetComponentsInChildren<Transform>();
            if (walking)
            {
                legs = new Joint[2]; knees = new Joint[2]; arms = new Joint[2];
                for (int i = 0; i < 2; i++)
                {
                    string prefix = i == 0 ? "Left" : "Right";
                    void Bind(Joint[] targets, string suffix, bool relaxArm = false)
                    {
                        var part = Array.Find(transforms, t => t.name == prefix + suffix);
                        if (part == null) return;
                        var rest = part.localRotation;
                        if (relaxArm && part.childCount != 0)
                        {
                            Vector3 current = (part.GetChild(0).position - part.position).normalized;
                            Vector3 relaxed = (Vector3.down + Vector3.Project(current, root.right) * .25f).normalized;
                            Quaternion align = Quaternion.FromToRotation(current, relaxed);
                            rest = Quaternion.Inverse(part.parent.rotation) * align * part.rotation;
                        }
                        targets[i] = new Joint(part, root.right, rest);
                    }
                    Bind(legs, "UpperLeg");
                    Bind(knees, "LowerLeg");
                    Bind(arms, "UpperArm", true);
                    arms[i].Rotate(0f);
                }
            }
            else
            {
                var pivots = new List<Joint>();
                var radii = new List<float>();
                foreach (var part in transforms)
                {
                    if (!part.name.StartsWith("Wheel_", StringComparison.Ordinal)) continue;
                    pivots.Add(new Joint(part, root.right, part.localRotation));
                    radii.Add(Mathf.Clamp(root.InverseTransformPoint(part.position).y, .13f, .75f));
                }
                wheels = pivots.ToArray();
                wheelRadius = radii.ToArray();
            }
        }

        internal void Step(float metres, float speed, float dt)
        {
            if (wheels != null)
            {
                // One continuous phase per axle, including differently sized front and back wheels.
                for (int i = 0; i < wheels.Length; i++)
                    if (metres > 0f && wheels[i].bone != null)
                        wheels[i].bone.localRotation = Quaternion.AngleAxis(metres / wheelRadius[i] * Mathf.Rad2Deg,
                            wheels[i].axis) * wheels[i].bone.localRotation;
                return;
            }
            phase = Mathf.Repeat(phase + metres * Mathf.PI * 2f / 1.40f, Mathf.PI * 2f);
            activity = Mathf.MoveTowards(activity, Mathf.Clamp01(speed / .7f), dt * 4f);
            for (int i = 0; i < 2; i++)
            {
                float wave = Mathf.Sin(phase + i * Mathf.PI);
                legs[i].Rotate(25f * wave * activity);
                knees[i].Rotate(Mathf.Max(0f, -wave) * 34f * activity);
                arms[i].Rotate(-19f * wave * activity);
            }
        }
    }
}
