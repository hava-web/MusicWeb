import { expect, test } from '@playwright/test'
import { ADMIN, SAMPLE_MP3, SEED } from './env'
import { audioState, playAndCaptureStream, readVerificationLink, signIn, signOut, uploadSampleTrack } from './helpers'

test('admin uploads an MP3; a guest gets the preview, the admin the full track', async ({ page }) => {
  const title = `E2E Upload ${Date.now()}`
  await page.goto('/')
  await signIn(page, ADMIN.email, ADMIN.password)
  await uploadSampleTrack(page, {
    title, albumTitle: SEED.uploadAlbum.title, artistName: SEED.artist.name, genreName: SEED.genre.name, file: SAMPLE_MP3,
  })
  await signOut(page)

  // Guest: the preview only.
  await page.goto(`/albums/${SEED.uploadAlbum.id}`)
  const guestStream = await playAndCaptureStream(page, title)
  expect(guestStream.headers()['content-type']).toBe('audio/mp4')
  await expect.poll(async () => (await audioState(page)).duration, { timeout: 15_000 }).toBeLessThan(31)
  expect((await audioState(page)).duration).toBeGreaterThan(25)

  // Admin: the full 40-second file, playable past the 30-second mark.
  await signIn(page, ADMIN.email, ADMIN.password)
  const fullStream = await playAndCaptureStream(page, title)
  expect(fullStream.headers()['content-type']).toBe('audio/mpeg')
  await expect.poll(async () => (await audioState(page)).duration, { timeout: 15_000 }).toBeGreaterThan(39)
  await expect.poll(async () => (await audioState(page)).paused, { timeout: 15_000 }).toBe(false)
  await page.locator('audio').evaluate((a: HTMLAudioElement) => { a.currentTime = 35 })
  await expect.poll(async () => (await audioState(page)).currentTime, { timeout: 15_000 }).toBeGreaterThan(36)
  await expect(page.getByRole('dialog', { name: 'Đăng nhập để nghe tiếp' })).toBeHidden()
})

test('register, verify by the dev email link, sign in, add to a playlist; it survives signing out and in', async ({ page }) => {
  const email = `listener-${Date.now()}@local.test`
  const password = 'e2e-throwaway-user-pw'
  const playlist = `E2E Playlist ${Date.now()}`

  await page.goto('/register')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Mật khẩu').fill(password)
  await page.getByLabel('Tên hiển thị').fill('E2E Listener')
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click()
  await expect(page.getByRole('status')).toBeVisible()

  await page.goto(await readVerificationLink(email))
  await expect(page.getByText('Email đã được xác minh. Bạn có thể đăng nhập.')).toBeVisible()

  await signIn(page, email, password)
  await page.goto('/library')
  await page.getByLabel('Tên playlist').fill(playlist)
  await page.getByRole('button', { name: 'Tạo playlist' }).click()
  await expect(page.getByRole('link', { name: playlist, exact: true })).toBeVisible()

  // The preview album's track is uploaded by seed.setup.ts.
  await page.goto(`/albums/${SEED.previewAlbum.id}`)
  await page.getByRole('button', { name: 'Thêm vào playlist' }).first().click()
  const add = page.waitForResponse((r) => /\/api\/me\/playlists\/[^/]+\/tracks$/.test(r.url()) && r.request().method() === 'POST')
  await page.getByRole('menuitem', { name: playlist }).click()
  expect((await add).status()).toBe(204)

  await signOut(page)
  await signIn(page, email, password)
  await page.goto('/library')
  await page.getByRole('link', { name: playlist, exact: true }).click()
  await expect(page.getByRole('heading', { name: playlist })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Phát E2E Preview Track$/ })).toBeVisible()
})
