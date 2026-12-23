import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import axios, { AxiosHeaders } from 'axios';
import { userRoleService } from './user-role.service';
import api from './api.service';
import { DataScope } from '../models/user-role.model';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  },
}));

const ok = (data: unknown = null) => ({ data: { success: true, data } });

describe('userRoleService (RBAC-FE-001 … RBAC-FE-010)', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // RBAC-FE-001
  it('getRoles_ShouldPassParams', async () => {
    const params = { search: 'tuyển', isActive: true, page: 2, pageSize: 5 };
    const response = ok({ items: [], meta: { total: 0 } });
    (api.get as Mock).mockResolvedValue(response);

    const result = await userRoleService.getRoles(params);

    expect(api.get).toHaveBeenCalledWith('/roles', { params });
    expect(result).toEqual(response.data);
  });

  // RBAC-FE-002
  it('getRoleById_ShouldCallCorrectUrl', async () => {
    (api.get as Mock).mockResolvedValue(ok({ id: 7 }));

    const result = await userRoleService.getRoleById(7);

    expect(api.get).toHaveBeenCalledWith('/roles/7');
    expect(result.data).toEqual({ id: 7 });
  });

  // RBAC-FE-003
  it('getRoleLevels_ShouldCallCorrectUrl', async () => {
    (api.get as Mock).mockResolvedValue(ok([]));

    await userRoleService.getRoleLevels();

    expect(api.get).toHaveBeenCalledWith('/roles/levels');
  });

  // RBAC-FE-004
  it('roleCrud_ShouldCallCorrectEndpoints', async () => {
    (api.post as Mock).mockResolvedValue(ok(10));
    (api.put as Mock).mockResolvedValue(ok());
    (api.delete as Mock).mockResolvedValue(ok());
    const createDto = { name: 'Thực tập', level: 4, description: null };
    const updateDto = { name: 'Thực tập sinh', level: 4, description: 'x', isActive: false };

    const created = await userRoleService.createRole(createDto);
    await userRoleService.updateRole(10, updateDto);
    await userRoleService.deleteRole(10);

    expect(created.data).toBe(10);
    expect(api.post).toHaveBeenCalledWith('/roles', createDto);
    expect(api.put).toHaveBeenCalledWith('/roles/10', updateDto);
    expect(api.delete).toHaveBeenCalledWith('/roles/10');
  });

  // RBAC-FE-005
  it('assignPermissions_ShouldIncludeRoleIdInBody', async () => {
    (api.put as Mock).mockResolvedValue(ok());
    const permissions = [{ permissionId: 3, dataScope: DataScope.OWN }];

    await userRoleService.assignPermissions(4, permissions);

    expect(api.put).toHaveBeenCalledWith('/roles/4/permissions', { roleId: 4, permissions });
  });

  // RBAC-FE-006
  it('cloneRole_ShouldSendJsonString', async () => {
    (api.post as Mock).mockResolvedValue(ok(11));

    await userRoleService.cloneRole(3, 'Tên');

    expect(api.post).toHaveBeenCalledWith('/roles/3/clone', 'Tên');

    // api.service tạo axios với 'Content-Type: application/json': transformRequest mặc định của axios
    // biến chuỗi thô thành chuỗi JSON hợp lệ cho [FromBody] string của BE.
    const headers = new AxiosHeaders({ 'Content-Type': 'application/json' });
    const [transform] = axios.defaults.transformRequest as Array<(this: unknown, data: unknown, headers: AxiosHeaders) => unknown>;
    expect(transform.call(axios.defaults, 'Tên', headers)).toBe('"Tên"');
    expect(String(headers.getContentType())).toContain('application/json');
  });

  // RBAC-FE-007
  it('logsAndTree_ShouldCallCorrectEndpoints', async () => {
    (api.get as Mock).mockResolvedValue(ok([]));

    await userRoleService.getRoleLogs(5);
    await userRoleService.getPermissionTree();

    expect(api.get).toHaveBeenNthCalledWith(1, '/roles/5/logs');
    expect(api.get).toHaveBeenNthCalledWith(2, '/permissions/tree');
  });

  // RBAC-FE-008
  it('userRoles_ShouldCallCorrectEndpoints', async () => {
    (api.get as Mock).mockResolvedValue(ok([1, 2]));
    (api.put as Mock).mockResolvedValue(ok());

    const roles = await userRoleService.getUserRoles(9);
    await userRoleService.assignUserRoles(9, [1, 3]);

    expect(roles.data).toEqual([1, 2]);
    expect(api.get).toHaveBeenCalledWith('/users/9/roles');
    expect(api.put).toHaveBeenCalledWith('/users/9/roles', [1, 3]);
  });

  // RBAC-FE-009
  it('summaryAndAssignUsers_ShouldCallCorrectEndpoints', async () => {
    (api.get as Mock).mockResolvedValue(ok([]));
    (api.put as Mock).mockResolvedValue(ok());

    await userRoleService.getUserPermissionSummary(9);
    await userRoleService.assignUsers(4, [9, 10]);

    expect(api.get).toHaveBeenCalledWith('/users/9/permissions-summary');
    expect(api.put).toHaveBeenCalledWith('/roles/4/users', [9, 10]);
  });

  // RBAC-FE-010
  it('directPermissions_ShouldCallCorrectEndpoints', async () => {
    (api.get as Mock).mockResolvedValue(ok([]));
    (api.put as Mock).mockResolvedValue(ok());
    const permissions = [{ permissionId: 3, dataScope: 'SITE' }];

    await userRoleService.getUserDirectPermissions(9);
    await userRoleService.assignUserDirectPermissions(9, permissions);

    expect(api.get).toHaveBeenCalledWith('/users/9/direct-permissions');
    expect(api.put).toHaveBeenCalledWith('/users/9/direct-permissions', permissions);
  });
});
