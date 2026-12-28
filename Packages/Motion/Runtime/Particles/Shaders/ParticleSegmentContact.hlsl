// Interior contacts of a solid distance link. Endpoint spheres and friction stay in
// CollideShapes. All input positions use the solver's current simulation origin.
#ifndef YU5H1LIB_PARTICLE_SEGMENT_CONTACT
#define YU5H1LIB_PARTICLE_SEGMENT_CONTACT

float3 SegmentPerpendicular(float3 axis)
{
    float3 seed = abs(axis.x) < abs(axis.y) ? float3(1, 0, 0) : float3(0, 1, 0);
    return normalize(cross(axis, seed));
}

// Select the nearest supporting plane of the box swept by the segment.
// The old midpoint breaks side ties when the centreline already cuts the solid.
void SegmentBoxAxis(float3 axis, float3 mid, float3 oldMid, float3 span, float3 extents,
    inout float best, inout float3 normal)
{
    float squared = dot(axis, axis);
    if (squared < 1e-14)
        return;
    float3 n = axis * rsqrt(squared);
    float side = dot(mid, n);
    if (side < 0.0 || (side == 0.0 && dot(oldMid, n) < 0.0))
        n = -n;
    float depth = dot(abs(n), extents) + abs(dot(span, n)) - abs(side);
    if (depth < best)
    {
        best = depth;
        normal = n;
    }
}

float3 SegmentBoxLocal(float3 p, Collider box)
{
    float3 offset = p - box.center.xyz;
    return float3(dot(offset, box.axisX.xyz), dot(offset, box.axisY.xyz), dot(offset, box.axisZ.xyz));
}

// In box space, the derivative of squared distance to the box is monotone.
// Outside the box this gives the rounded edge/corner normal. Inside, use the
// three face axes and the three segment/edge cross axes for a separating plane.
bool SegmentBoxPlane(float3 a, float3 b, float3 oldMid, float radius, Collider box,
    out float3 normal, out float support)
{
    normal = 0.0;
    support = 0.0;
    float3 x = SegmentBoxLocal(a, box);
    float3 y = SegmentBoxLocal(b, box);
    float3 e = box.halfExtents.xyz;
    if (any(min(x, y) >= e + radius) || any(max(x, y) <= -e - radius))
        return false;

    float3 d = y - x;
    float3 dx = x - clamp(x, -e, e);
    float3 dy = y - clamp(y, -e, e);
    if ((dot(dx, dx) > 0.0 && dot(dx, d) >= 0.0) ||
        (dot(dy, dy) > 0.0 && dot(dy, d) <= 0.0))
        return false;

    float lo = 0.0;
    float hi = 1.0;
    float3 diff = 0.0;
    [loop]
    for (int iteration = 0; iteration < 20; iteration++)
    {
        float t = (lo + hi) * 0.5;
        float3 p = x + d * t;
        diff = p - clamp(p, -e, e);
        float slope = dot(diff, d);
        if (slope == 0.0)
            break;
        if (slope < 0.0)
            lo = t;
        else
            hi = t;
    }
    float distanceSquared = dot(diff, diff);
    if (distanceSquared >= radius * radius)
        return false;

    float3 n = 0.0;
    if (distanceSquared > 1e-12)
        n = diff * rsqrt(distanceSquared);
    else
    {
        float best = 1e30;
        float3 mid = (x + y) * 0.5;
        float3 span = d * 0.5;
        float3 old = SegmentBoxLocal(oldMid, box);
        float3 u = float3(1, 0, 0);
        float3 v = float3(0, 1, 0);
        float3 w = float3(0, 0, 1);
        SegmentBoxAxis(u, mid, old, span, e, best, n);
        SegmentBoxAxis(v, mid, old, span, e, best, n);
        SegmentBoxAxis(w, mid, old, span, e, best, n);
        SegmentBoxAxis(cross(d, u), mid, old, span, e, best, n);
        SegmentBoxAxis(cross(d, v), mid, old, span, e, best, n);
        SegmentBoxAxis(cross(d, w), mid, old, span, e, best, n);
    }
    normal = n.x * box.axisX.xyz + n.y * box.axisY.xyz + n.z * box.axisZ.xyz;
    support = dot(abs(n), e) + radius;
    return true;
}

// Closest pair on the link and a capsule axis. A sphere is a zero-length axis.
bool SegmentRoundPlane(float3 a, float3 b, float3 oldMid, float radius, Collider shape,
    out float3 normal, out float support)
{
    normal = 0.0;
    support = 0.0;
    float3 c = shape.shape == SHAPE_SPHERE ? shape.center.xyz : shape.pointA.xyz;
    float3 axis = shape.shape == SHAPE_SPHERE ? float3(0, 0, 0) : shape.pointB.xyz - c;
    float3 d = b - a;
    float3 rel = a - c;
    float dd = dot(d, d);
    float ee = dot(axis, axis);
    float de = dot(d, axis);
    float dr = dot(d, rel);
    float er = dot(axis, rel);
    float3 perp = cross(d, axis);
    float det = dot(perp, perp);
    float t = 0.0;
    if (ee > 1e-12)
    {
        float s0 = det > 1e-10 * dd * ee ? saturate((de * er - dr * ee) / det) : 0.5;
        t = saturate((er + de * s0) / ee);
    }
    float s = (de * t - dr) / dd;
    if (s <= 0.0 || s >= 1.0)
        return false;
    float3 delta = rel + d * s - axis * t;
    float reach = radius + shape.center.w;
    float dist2 = dot(delta, delta);
    if (dist2 >= reach * reach)
        return false;
    if (dist2 > 1e-12)
        normal = delta * rsqrt(dist2);
    else
    {
        float3 hint = oldMid - c - axis * t;
        float3 tangent = hint - d * (dot(hint, d) / dd);
        normal = det > 1e-10 * dd * ee ? normalize(perp)
            : (dot(tangent, tangent) > 1e-12 ? normalize(tangent) : SegmentPerpendicular(d));
        if (dot(normal, hint) < 0.0)
            normal = -normal;
    }
    support = dot(c - shape.center.xyz, normal) + max(0.0, dot(axis, normal)) + reach;
    return true;
}

// Distance from the collider centre to its supporting plane in direction n.
float SegmentSupport(Collider shape, float3 n, float radius)
{
    if (shape.shape == SHAPE_BOX)
    {
        float3 local = float3(dot(n, shape.axisX.xyz), dot(n, shape.axisY.xyz), dot(n, shape.axisZ.xyz));
        return dot(abs(local), shape.halfExtents.xyz) + radius;
    }
    float reach = shape.center.w + radius;
    if (shape.shape == SHAPE_SPHERE)
        return reach;
    return reach + max(dot(shape.pointA.xyz - shape.center.xyz, n), dot(shape.pointB.xyz - shape.center.xyz, n));
}

// Turn the minimum translation plane toward the pin until it just contains the pin.
// For opposing normals use the fixed end's side directly to avoid a zero bisector.
bool SegmentPinnedPlane(Collider shape, float radius, float3 pin, float3 separation,
    inout float3 n, inout float support)
{
    float len = length(separation);
    if (!(len > 1e-7))
        return false;
    float3 outside = separation / len;
    support = SegmentSupport(shape, outside, radius);
    if (dot(pin, outside) < support - 1e-6)
        return false;
    float3 inside = n;
    if (dot(inside, outside) > -0.99999)
    {
        [loop]
        for (int i = 0; i < 14; i++)
        {
            float3 candidate = normalize(inside + outside);
            float distanceToPlane = SegmentSupport(shape, candidate, radius);
            if (dot(pin, candidate) >= distanceToPlane)
            {
                outside = candidate;
                support = distanceToPlane;
            }
            else
                inside = candidate;
        }
    }
    n = outside;
    return true;
}

// Use a common translation for a free pair so a deep crossing does not collapse
// the two endpoints. With one fixed end, swing the link onto its support plane.
bool SegmentContact(float4 a, float4 b, float3 prevA, float3 prevB, float radius, Collider shape,
    out float3 correctionA, out float3 correctionB)
{
    correctionA = 0.0;
    correctionB = 0.0;
    float3 d = b.xyz - a.xyz;
    float dd = dot(d, d);
    if (dd <= 1e-12 || (a.w == 0.0 && b.w == 0.0))
        return false;
    float3 oldMid = (prevA + prevB) * 0.5;
    float3 n;
    float support;
    bool hit;
    if (shape.shape == SHAPE_BOX)
        hit = SegmentBoxPlane(a.xyz, b.xyz, oldMid, radius, shape, n, support);
    else
        hit = SegmentRoundPlane(a.xyz, b.xyz, oldMid, radius, shape, n, support);
    if (!hit)
        return false;
    float3 x = a.xyz - shape.center.xyz;
    float3 y = b.xyz - shape.center.xyz;
    if (a.w > 0.0 && b.w > 0.0)
    {
        float depth = support - min(dot(x, n), dot(y, n));
        if (depth <= 0.0)
            return false;
        correctionA = n * depth;
        correctionB = correctionA;
        return true;
    }

    float3 pin = a.w == 0.0 ? x : y;
    float3 link = a.w == 0.0 ? d : -d;
    if (dot(pin, n) < support - 1e-6)
    {
        float3 closest = 0.0;
        if (shape.shape == SHAPE_BOX)
        {
            float3 e = shape.halfExtents.xyz;
            float3 p = clamp(SegmentBoxLocal(pin + shape.center.xyz, shape), -e, e);
            closest = p.x * shape.axisX.xyz + p.y * shape.axisY.xyz + p.z * shape.axisZ.xyz;
        }
        else if (shape.shape == SHAPE_CAPSULE)
        {
            float3 offset = shape.pointA.xyz - shape.center.xyz;
            float3 axis = shape.pointB.xyz - shape.pointA.xyz;
            closest = offset + axis * saturate(dot(pin - offset, axis) / max(dot(axis, axis), 1e-12));
        }
        if (!SegmentPinnedPlane(shape, radius, pin, pin - closest, n, support))
            return false;
    }
    float target = min(0.0, support - dot(pin, n));
    float projected = dot(link, n);
    if (projected >= target)
        return false;
    float3 tangent = link - n * projected;
    float3 unit = dot(tangent, tangent) > 1e-12 ? normalize(tangent) : SegmentPerpendicular(n);
    float3 adjustment = n * target + unit * sqrt(max(0.0, dd - target * target)) - link;
    if (a.w == 0.0)
        correctionB = adjustment;
    else
        correctionA = adjustment;
    return true;
}

#endif
