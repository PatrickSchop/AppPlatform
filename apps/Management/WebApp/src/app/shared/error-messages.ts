import { describeApiError } from '@patrickschop/app-client';

/** Text per error code. The codes are defined in apps/Management/Api/ManagementErrors.cs. */
export const managementMessages: Record<string, string> = {
  not_found: 'This item was not found. It may have been deleted.',
  invalid_app_id: 'The address of this page is not valid.',
  invalid_ids: 'The address of this page is not valid.',
  actor_not_registered: 'Your account is not registered in the management app.',
  cannot_disable_management: 'The management application cannot be disabled',
  role_not_deprecated: 'Only deprecated roles can be deleted',
  role_in_use: 'This role is still assigned to members',
  single_tenant_app: 'Single-tenant applications cannot have additional tenants',
  last_tenant: 'An application must keep at least one tenant',
  default_team: 'The Default team cannot be deleted or renamed',
  cannot_rename_management: 'The tenant of the management application cannot be renamed',
  last_admin: 'This would leave no administrator',
  team_not_found: 'The selected team no longer exists',
  team_not_in_application: 'The selected team does not belong to this application',
  team_required: 'Select a team',
  invalid_roles: 'One of the selected roles is not available in this application',
  deprecated_role: 'A deprecated role cannot be assigned',
  cross_app_role: 'A role of another application cannot be assigned',
  invitation_expired: 'This invitation has expired. Ask an administrator for a new link.',
  invitation_used: 'This invitation has already been used',
  already_bound: 'This user account is already linked to an identity',
  identity_already_registered: 'Your identity is already registered in the system',
};

/** One sentence for the user about a failed API call. */
export function describeError(error: unknown): string {
  return describeApiError(error, { codeMessages: managementMessages, apiName: 'The management API' });
}
