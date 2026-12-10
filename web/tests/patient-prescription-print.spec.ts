import { expect, test, type Page } from '@playwright/test';

const prescription = {
  id: '11111111-1111-4111-8111-111111111111', branchId: 1, branchName: 'SYNTHETIC Clinic',
  prescribedOn: '2026-11-10', diagnosis: 'SYNTHETIC diagnosis', prescriberName: 'SYNTHETIC Dentist',
  prescriberEmployeeId: 7, version: 1, patientCode: 'BN-SYNTHETIC', patientName: 'SYNTHETIC Patient',
  items: [{ medicineId: '22222222-2222-4222-8222-222222222222', medicineName: 'SYNTHETIC medicine', quantity: 2, unit: 'viên' }],
};

async function prepare(page: Page) {
  await page.addInitScript(() => {
    sessionStorage.setItem('dcms.web.access-token', 'synthetic');
    window.print = () => { document.body.dataset.printInvoked = 'true'; };
  });
  await page.route('**/api/**', route => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/api/auth/me') return route.fulfill({ json: {
      id: 7, accountType: 'Staff', fullName: 'SYNTHETIC dentist', roles: ['Dentist'],
      effectiveRoles: ['Dentist'], permissions: ['patients.read', 'prescriptions.read'],
    } });
    if (path === '/api/auth/session/idle') return route.fulfill({ json: {
      serverNow: new Date().toISOString(), deadlineAt: new Date(Date.now() + 1200000).toISOString(), activityVersion: 1,
    } });
    if (path === '/api/patients/1') return route.fulfill({ json: {
      id: 1, fullName: 'SYNTHETIC Patient', patientCode: 'BN-SYNTHETIC', birthDate: null, gender: null, link: {}, intakeHistory: [],
    } });
    if (path === '/api/prescriptions/patients/1') return route.fulfill({ json: [prescription] });
    return route.fulfill({ status: 404, json: { code: 'MSG42', message: 'Synthetic endpoint not configured' } });
  });
}

test('saved prescription view prints only from its read-only detail', async ({ page }) => {
  await prepare(page);
  await page.goto('/patients/1?tab=prescriptions');
  await page.getByRole('button', { name: 'Xem', exact: true }).click();

  await expect(page.getByRole('button', { name: 'Xem trước bản in', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'In đơn thuốc', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Xem trước bản in', exact: true }).click();
  await expect(page.locator('.rx-print-wrap .ant-modal-title')).toHaveText('Xem trước bản in');
  await expect(page.getByRole('button', { name: 'In đơn thuốc', exact: true })).toBeVisible();
  await expect(page.locator('.rx-print-wrap')).toHaveCount(1);
  await page.emulateMedia({ media: 'print' });
  await expect(page.locator('.rx-print-wrap')).toHaveCSS('visibility', 'visible');
  await expect(page.locator('.staff-sidebar')).toHaveCSS('visibility', 'hidden');
  await expect(page.locator('.rx-print-wrap .ant-modal-close')).toHaveCSS('display', 'none');
  await page.emulateMedia({ media: 'screen' });
  await page.getByRole('button', { name: 'In đơn thuốc', exact: true }).click();
  await expect(page.locator('body')).toHaveAttribute('data-print-invoked', 'true');
});
