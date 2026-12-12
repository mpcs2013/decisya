namespace Decisya.Modules.Tenancy.Contracts;

/// <summary>
/// One row of <c>GET /api/tenancy/members</c> (issue #21, G2, Story 3; reshaped by #402). <c>Role</c> is
/// <c>"Owner"</c> or <c>"Member"</c>. <c>IsCaller</c> is <see langword="true"/> for the caller's own membership.
/// Carries no person id and no identity id (ADR-0028 decision 6).
/// </summary>
public sealed record MemberDto(string Role, bool IsCaller);
