using UnityEngine;

/// <summary>
/// Short, host-owned history of LAN player damage colliders. A client draws
/// other players behind the newest snapshot, so a validated client shot can
/// trace those same historical player hitboxes without moving a player root,
/// movement controller, or any map geometry.
/// </summary>
public sealed class Cs2LanHitboxHistory
{
    public const float MaximumRewindSeconds = 0.35f;
    private const float MaximumRenderLagBehindSnapshot = 0.20f;
    private const float ClockTolerance = 0.015f;
    private const float TeleportDistanceMeters = 2.5f;
    private const int FrameCapacity = 16;
    private const int MaximumPlayers = Cs2LanHostOptions.MaxPlayers;

    private struct TargetState
    {
        public int Id;
        public Cs2Damageable Damageable;
        public CapsuleCollider Body;
        public SphereCollider Head;
        public Vector3 BodyPosition;
        public Quaternion BodyRotation;
        public float BodyHeight;
        public Vector3 BodyCenter;
        public Vector3 HeadPosition;
        public Quaternion HeadRotation;
        public Vector3 HeadCenter;
    }

    private sealed class Frame
    {
        public uint Sequence;
        public float HostTime;
        public int Round;
        public int Count;
        public readonly TargetState[] Targets = new TargetState[MaximumPlayers];
    }

    private struct SavedTarget
    {
        public CapsuleCollider Body;
        public SphereCollider Head;
        public Vector3 BodyLocalPosition;
        public Quaternion BodyLocalRotation;
        public float BodyHeight;
        public Vector3 BodyCenter;
        public Vector3 HeadLocalPosition;
        public Quaternion HeadLocalRotation;
        public Vector3 HeadCenter;
    }

    private readonly Frame[] frames = new Frame[FrameCapacity];
    private readonly SavedTarget[] saved = new SavedTarget[MaximumPlayers];
    private Frame captureFrame;
    private int nextFrame;
    private int frameCount;
    private int savedCount;
    private bool rewound;

    public Cs2LanHitboxHistory()
    {
        for (int i = 0; i < frames.Length; i++) frames[i] = new Frame();
    }

    /// <summary>Discard old positions on host shutdown, map change, or a
    /// round restart. This also restores an interrupted rewind.</summary>
    public void Clear()
    {
        EndRewind();
        captureFrame = null;
        nextFrame = 0;
        frameCount = 0;
    }

    /// <summary>Start recording the exact snapshot sequence and host time
    /// written into a packet. Call CaptureTarget for its host and each peer,
    /// then EndCapture before sending that packet.</summary>
    public void BeginCapture(uint sequence, float hostTime, int round)
    {
        captureFrame = null;
        if (rewound || sequence == 0 || !Finite(hostTime) ||
            hostTime < 0f || round < 0) return;
        Frame frame = frames[nextFrame];
        frame.Sequence = sequence;
        frame.HostTime = hostTime;
        frame.Round = round;
        frame.Count = 0;
        captureFrame = frame;
    }

    public void CaptureTarget(int playerId, Cs2Damageable damageable)
    {
        if (captureFrame == null || captureFrame.Count >= MaximumPlayers ||
            playerId < 0 || damageable == null || !damageable.IsAlive ||
            damageable.Team == Cs2MatchTeam.Neutral) return;
        Transform bodyTransform = damageable.transform.Find("Body");
        Transform headTransform = damageable.transform.Find("Head");
        if (bodyTransform == null || headTransform == null) return;
        CapsuleCollider body = bodyTransform.GetComponent<CapsuleCollider>();
        SphereCollider head = headTransform.GetComponent<SphereCollider>();
        if (body == null || head == null || !body.enabled || !head.enabled)
            return;
        for (int i = 0; i < captureFrame.Count; i++)
            if (captureFrame.Targets[i].Id == playerId) return;
        captureFrame.Targets[captureFrame.Count++] = new TargetState
        {
            Id = playerId,
            Damageable = damageable,
            Body = body,
            Head = head,
            BodyPosition = bodyTransform.position,
            BodyRotation = bodyTransform.rotation,
            BodyHeight = body.height,
            BodyCenter = body.center,
            HeadPosition = headTransform.position,
            HeadRotation = headTransform.rotation,
            HeadCenter = head.center
        };
    }

    public void EndCapture()
    {
        if (captureFrame == null) return;
        captureFrame = null;
        nextFrame = (nextFrame + 1) % FrameCapacity;
        frameCount = Mathf.Min(frameCount + 1, FrameCapacity);
    }

    /// <summary>Return false and leave current hitboxes untouched if the
    /// requested snapshot or render time cannot be verified. Always call
    /// EndRewind in a finally block when this returns true.</summary>
    public bool TryBeginRewind(int shooterId, uint seenSnapshotSequence,
        float renderedHostTime, float now, int round)
    {
        if (rewound || captureFrame != null || seenSnapshotSequence == 0 ||
            !Finite(renderedHostTime) || !Finite(now) ||
            renderedHostTime < 0f || now < 0f || round < 0) return false;
        Frame reference = FindReference(seenSnapshotSequence, round);
        if (reference == null || reference.HostTime > now + ClockTolerance ||
            now - reference.HostTime > MaximumRewindSeconds ||
            renderedHostTime > reference.HostTime ||
            renderedHostTime < reference.HostTime - MaximumRenderLagBehindSnapshot ||
            renderedHostTime > now + ClockTolerance ||
            now - renderedHostTime > MaximumRewindSeconds)
            return false;

        Frame before = null;
        Frame after = null;
        for (int i = 0; i < frameCount; i++)
        {
            Frame candidate = frames[i];
            if (candidate.Round != round ||
                candidate.Sequence > seenSnapshotSequence ||
                candidate.HostTime > reference.HostTime) continue;
            if (candidate.HostTime <= renderedHostTime &&
                (before == null || candidate.HostTime > before.HostTime))
                before = candidate;
            if (candidate.HostTime >= renderedHostTime &&
                (after == null || candidate.HostTime < after.HostTime))
                after = candidate;
        }
        // A render time outside captured history is not evidence of where a
        // target was. Let the ordinary current-position trace handle it.
        if (before == null || after == null) return false;

        savedCount = 0;
        float blend = before == after ? 0f :
            Mathf.InverseLerp(before.HostTime, after.HostTime,
                renderedHostTime);
        for (int i = 0; i < after.Count; i++)
        {
            TargetState newer = after.Targets[i];
            if (newer.Id == shooterId || newer.Damageable == null ||
                !newer.Damageable.IsAlive || newer.Body == null ||
                newer.Head == null || !newer.Body.enabled ||
                !newer.Head.enabled) continue;
            TargetState older = newer;
            for (int j = 0; j < before.Count; j++)
                if (before.Targets[j].Id == newer.Id &&
                    before.Targets[j].Damageable == newer.Damageable &&
                    before.Targets[j].Body == newer.Body &&
                    before.Targets[j].Head == newer.Head)
                {
                    older = before.Targets[j];
                    break;
                }
            CapsuleCollider body = newer.Body;
            SphereCollider head = newer.Head;
            // A respawn, team change, or teleport is a discontinuity, not a
            // position to blend through. The client resets its visible pose
            // on a large jump, so leave that target at its current hitbox
            // until normal snapshot history has resumed.
            float teleportDistanceSq = TeleportDistanceMeters *
                TeleportDistanceMeters;
            if ((newer.BodyPosition - older.BodyPosition).sqrMagnitude >
                    teleportDistanceSq ||
                (body.transform.position - newer.BodyPosition).sqrMagnitude >
                    teleportDistanceSq)
                continue;
            saved[savedCount++] = new SavedTarget
            {
                Body = body,
                Head = head,
                BodyLocalPosition = body.transform.localPosition,
                BodyLocalRotation = body.transform.localRotation,
                BodyHeight = body.height,
                BodyCenter = body.center,
                HeadLocalPosition = head.transform.localPosition,
                HeadLocalRotation = head.transform.localRotation,
                HeadCenter = head.center
            };
            body.transform.SetPositionAndRotation(
                Vector3.Lerp(older.BodyPosition, newer.BodyPosition, blend),
                Quaternion.Slerp(older.BodyRotation, newer.BodyRotation, blend));
            body.height = Mathf.Lerp(older.BodyHeight, newer.BodyHeight, blend);
            body.center = Vector3.Lerp(older.BodyCenter, newer.BodyCenter, blend);
            head.transform.SetPositionAndRotation(
                Vector3.Lerp(older.HeadPosition, newer.HeadPosition, blend),
                Quaternion.Slerp(older.HeadRotation, newer.HeadRotation, blend));
            head.center = Vector3.Lerp(older.HeadCenter, newer.HeadCenter,
                blend);
        }
        if (savedCount == 0) return false;
        Physics.SyncTransforms();
        rewound = true;
        return true;
    }

    public void EndRewind()
    {
        if (!rewound) return;
        for (int i = savedCount - 1; i >= 0; i--)
        {
            SavedTarget target = saved[i];
            if (target.Body != null)
            {
                target.Body.transform.localPosition = target.BodyLocalPosition;
                target.Body.transform.localRotation = target.BodyLocalRotation;
                target.Body.height = target.BodyHeight;
                target.Body.center = target.BodyCenter;
            }
            if (target.Head != null)
            {
                target.Head.transform.localPosition = target.HeadLocalPosition;
                target.Head.transform.localRotation = target.HeadLocalRotation;
                target.Head.center = target.HeadCenter;
            }
        }
        savedCount = 0;
        rewound = false;
        Physics.SyncTransforms();
    }

    private Frame FindReference(uint sequence, int round)
    {
        for (int i = 0; i < frameCount; i++)
            if (frames[i].Sequence == sequence && frames[i].Round == round)
                return frames[i];
        return null;
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
