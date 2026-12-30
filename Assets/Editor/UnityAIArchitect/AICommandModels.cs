using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityAIArchitect
{
    /// <summary>
    /// Root wrapper for Unity's JsonUtility, which cannot deserialize bare JSON arrays.
    /// </summary>
    [Serializable]
    public class AIActionPlan
    {
        public List<AICommand> commands = new List<AICommand>();
    }

    /// <summary>
    /// Strongly-typed command emitted by the LLM.
    /// Supported types: create_primitive, add_component, create_script, attach_script, set_transform.
    /// </summary>
    [Serializable]
    public class AICommand
    {
        public string type;

        // Primitive / Object creation
        public string name;
        public string primitiveType; // Cube, Sphere, Plane, Cylinder, Capsule
        public float[] position;     // [x, y, z]
        public float[] rotation;     // [x, y, z] Euler angles
        public float[] scale;        // [x, y, z]
        public string colorHex;      // e.g. "#4CAF50"

        // Component / Transform targeting
        public string targetName;
        public string componentType; // e.g. Rigidbody, BoxCollider, Light

        // Script generation & attachment (Pass 3)
        public string scriptName;
        public string code;

        public Vector3 GetPosition() => ToVector3(position, Vector3.zero);
        public Vector3 GetRotation() => ToVector3(rotation, Vector3.zero);
        public Vector3 GetScale() => ToVector3(scale, Vector3.one);

        private static Vector3 ToVector3(float[] arr, Vector3 fallback)
        {
            if (arr == null || arr.Length < 3) return fallback;
            return new Vector3(arr[0], arr[1], arr[2]);
        }
    }

    /// <summary>
    /// Result returned by the validation pass before any scene mutation occurs.
    /// </summary>
    public class ValidationReport
    {
        public bool IsValid => errors.Count == 0;
        public List<string> errors = new List<string>();
        public List<string> warnings = new List<string>();
    }
}