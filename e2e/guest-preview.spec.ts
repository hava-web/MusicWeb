import { expect, test } from '@playwright/test'
import { PREVIEW_TRACK_TITLE, SEED } from './env'
import { audioState, playAndCaptureStream } from './helpers'

test('guest plays a track from an album, it stops at 30 seconds and the sign-in prompt opens', async ({ page }) => {
  await page.goto(`/albums/${SEED.previewAlbum.id}`)
  await expect(page.getByRole('heading', { name: SEED.previewAlbum.title })).toBeVisible()

  const started = Date.now()
  const stream = await playAndCaptureStream(page, PREVIEW_TRACK_TITLE)
  expect(stream.headers()['content-type']).toBe('audio/mp4') // the 30-second preview file
  await expect.poll(async () => (await audioState(page)).paused, { timeout: 15_000 }).toBe(false)

  const prompt = page.getByRole('dialog', { name: 'Đăng nhập để nghe tiếp' })
  await expect(prompt).toBeVisible({ timeout: 60_000 })
  expect(Date.now() - started).toBeGreaterThanOrEqual(28_000)
  const audio = await audioState(page)
  expect(audio.paused).toBe(true)
  expect(audio.currentTime).toBe(0)
  expect(audio.duration).toBeLessThan(31) // the guest never received the 40-second file

  await prompt.getByRole('button', { name: 'Đăng nhập' }).click()
  await expect(page.getByRole('dialog', { name: 'Đăng nhập', exact: true })).toBeVisible()
})
