using UnityEngine;

[ExecuteAlways]
public class MoveByCameraAxis : MonoBehaviour
{
    public enum CameraAxis
    {
        X,
        Y,
        Z
    }

    [Header("Reference Camera")]
    [SerializeField] private Camera targetCamera;

    [Header("Camera Axis")]
    [SerializeField] private CameraAxis cameraAxis = CameraAxis.Z;

    [Header("Camera Axis Range")]
    [SerializeField] private float cameraValueAtA = -10f;
    [SerializeField] private float cameraValueAtB = 10f;

    [Header("Move Points")]
    [SerializeField] private Vector3 pointA = new Vector3(-3f, 0f, 0f);
    [SerializeField] private Vector3 pointB = new Vector3(3f, 0f, 0f);

    [Header("Options")]
    [SerializeField] private bool useLocalPosition = false;
    [SerializeField] private bool clamp01 = true;

    [Header("Gizmos")]
    [SerializeField] private bool drawGizmos = true;
    [SerializeField] private float pointSize = 0.25f;

    private void Reset()
    {
        targetCamera = Camera.main;
    }

    private void Update()
    {
        if (targetCamera == null)
        {
            return;
        }

        float cameraValue = GetCameraAxisValue();

        float range = cameraValueAtB - cameraValueAtA;

        if (Mathf.Approximately(range, 0f))
        {
            return;
        }

        float t;

        if (clamp01)
        {
            t = Mathf.InverseLerp(cameraValueAtA, cameraValueAtB, cameraValue);
        }
        else
        {
            t = (cameraValue - cameraValueAtA) / range;
        }

        Vector3 newPosition;

        if (clamp01)
        {
            newPosition = Vector3.Lerp(pointA, pointB, t);
        }
        else
        {
            newPosition = Vector3.LerpUnclamped(pointA, pointB, t);
        }

        if (useLocalPosition)
        {
            transform.localPosition = newPosition;
        }
        else
        {
            transform.position = newPosition;
        }
    }

    private float GetCameraAxisValue()
    {
        Vector3 cameraPosition = targetCamera.transform.position;

        switch (cameraAxis)
        {
            case CameraAxis.X:
                return cameraPosition.x;

            case CameraAxis.Y:
                return cameraPosition.y;

            case CameraAxis.Z:
            default:
                return cameraPosition.z;
        }
    }

    private void OnDrawGizmos()
    {
        if (!drawGizmos)
        {
            return;
        }

        Vector3 a = GetWorldPoint(pointA);
        Vector3 b = GetWorldPoint(pointB);

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(a, b);

        Gizmos.color = Color.green;
        Gizmos.DrawSphere(a, pointSize);

        Gizmos.color = Color.red;
        Gizmos.DrawSphere(b, pointSize);

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, pointSize * 1.25f);
    }

    private Vector3 GetWorldPoint(Vector3 point)
    {
        if (!useLocalPosition)
        {
            return point;
        }

        if (transform.parent != null)
        {
            return transform.parent.TransformPoint(point);
        }

        return point;
    }
}