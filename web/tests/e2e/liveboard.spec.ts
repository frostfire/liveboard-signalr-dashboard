import { expect, test } from '@playwright/test'

test('two clients share presence and live case activity', async ({ browser }) => {
  const first = await browser.newPage()
  const second = await browser.newPage()

  await first.goto('/')
  await second.goto('/')

  await expect(first.getByText('connected', { exact: true })).toBeVisible({ timeout: 15_000 })
  await expect(second.getByText('connected', { exact: true })).toBeVisible({ timeout: 15_000 })

  await expect.poll(async () => first.getByText('viewing').count(), { timeout: 15_000 }).toBeGreaterThanOrEqual(2)
  await expect.poll(async () => second.getByText('viewing').count(), { timeout: 15_000 }).toBeGreaterThanOrEqual(2)

  await first.getByRole('button', { name: 'Editing' }).click()
  await expect(second.getByText('editing')).toBeVisible({ timeout: 15_000 })

  await first.getByRole('button', { name: 'Simulate activity' }).click()
  await expect(second.locator('ol li').filter({ hasText: /Submitted|InReview|Approved|Closed/ }).first()).toBeVisible({
    timeout: 15_000,
  })
  await expect(second.getByText('Changed by')).toBeVisible({ timeout: 15_000 })

  await first.close()
  await second.close()
})
