using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainLayerSpace
    {
        public static Matrix4x4 DisplayMatrix(Transform mapRoot, float depth, Vector2 displayOffset = default)
            => mapRoot.localToWorldMatrix * Matrix4x4.Translate(new Vector3(displayOffset.x, displayOffset.y, depth));

        public static bool TryAuthorPoint(Matrix4x4 display, Ray ray, out Vector2 authorPoint)
        {
            authorPoint = default;
            Vector3 normal = Vector3.Cross(display.MultiplyVector(Vector3.right), display.MultiplyVector(Vector3.up)).normalized;
            if (Mathf.Abs(Vector3.Dot(ray.direction.normalized, normal)) < .0001f) return false;
            var plane = new Plane(normal, display.MultiplyPoint3x4(Vector3.zero));
            if (!plane.Raycast(ray, out float distance) || distance <= 0) return false;
            authorPoint = display.inverse.MultiplyPoint3x4(ray.GetPoint(distance));
            return true;
        }
    }
}
