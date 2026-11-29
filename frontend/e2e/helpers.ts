import fs from 'node:fs'
import { expect, type Page, type Response } from '@playwright/test'
import { LOG_FILE } from './env'

/** Signs in through the sidebar's login modal. */
export async function signIn(page: Page, email: string, password: string) {
  await page.getByRole('banner').getByRole('button', { name: 'Đăng nhập' }).click()
  const modal = page.getByRole('dialog', { name: 'Đăng nhập' })
  await modal.getByLabel('Email').fill(email)
  await modal.getByLabel('Mật khẩu').fill(password)
  await modal.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(modal).toBeHidden()
  await expect(page.getByRole('button', { name: 'Đăng xuất' })).toBeVisible()
}

export async function signOut(page: Page) {
  await page.getByRole('button', { name: 'Đăng xuất' }).click()
  await expect(page.getByRole('banner').getByRole('button', { name: 'Đăng nhập' })).toBeVisible()
}

/** Clicks the track's play button and returns the first stream response it triggers. */
export async function playAndCaptureStream(page: Page, title: string): Promise<Response> {
  const stream = page.waitForResponse((r) => /\/api\/tracks\/[^/]+\/stream$/.test(new URL(r.url()).pathname))
  await page.getByRole('button', { name: `Phát ${title}` }).click()
  return stream
}

/** The single app audio element's state. */
export const audioState = (page: Page) =>
  page.locator('audio').evaluate((a: HTMLAudioElement) => ({
    duration: a.duration, currentTime: a.currentTime, paused: a.paused,
  }))

/**
 * Waits for the console email sender to log a verification link for `email` and returns it.
 * The sender logs "Email to {to}: {subject}" followed by the body, which holds the link.
 */
export async function readVerificationLink(email: string, timeoutMs = 15_000): Promise<string> {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    const log = fs.existsSync(LOG_FILE) ? fs.readFileSync(LOG_FILE, 'utf8') : ''
    const at = log.lastIndexOf(`Email to ${email}`)
    if (at >= 0) {
      const match = /https?:\/\/\S+\/verify-email\?token=[A-Za-z0-9_\-%.~]+/.exec(log.slice(at))
      if (match) return match[0]
    }
    await new Promise((r) => setTimeout(r, 250))
  }
  throw new Error(`No verification link for ${email} in ${LOG_FILE}`)
}

/** Uploads the sample MP3 through the admin form (the admin must be signed in) and returns the new track id. */
export async function uploadSampleTrack(
  page: Page, track: { title: string; albumTitle: string; artistName: string; genreName: string; file: string },
): Promise<string> {
  await page.goto('/admin/upload')
  await expect(page.getByRole('heading', { name: 'Tải bài hát lên' })).toBeVisible()
  await page.getByLabel('Tên bài hát').fill(track.title)
  await page.getByLabel('Tệp âm thanh').setInputFiles(track.file)
  await page.getByLabel('Tìm album').fill(track.albumTitle)
  await page.getByRole('button', { name: `Chọn album ${track.albumTitle}` }).click()
  await page.getByLabel('Tìm nghệ sĩ').fill(track.artistName)
  await page.getByRole('button', { name: `Chọn nghệ sĩ ${track.artistName}` }).click()
  // Genres are picked as chips on the admin form (the chip's accessible name is the genre name).
  await page.getByRole('button', { name: track.genreName, exact: true }).click()
  await page.getByRole('button', { name: 'Tải lên', exact: true }).click()
  const done = page.getByRole('status').filter({ hasText: 'Đã tải lên:' })
  await expect(done).toBeVisible({ timeout: 30_000 })
  const id = /\(mã ([0-9a-f-]{36})\)/.exec((await done.textContent()) ?? '')?.[1]
  if (!id) throw new Error('Upload succeeded but no track id was shown')
  return id
}
