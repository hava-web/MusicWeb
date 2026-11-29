import { test } from '@playwright/test'
import { ADMIN, PREVIEW_TRACK_TITLE, SAMPLE_MP3, SEED } from './env'
import { signIn, signOut, uploadSampleTrack } from './helpers'

// The guest-preview scenario needs a playable track; upload one into the preview album.
test('seed: admin uploads the preview track', async ({ page }) => {
  await page.goto('/')
  await signIn(page, ADMIN.email, ADMIN.password)
  await uploadSampleTrack(page, {
    title: PREVIEW_TRACK_TITLE, albumTitle: SEED.previewAlbum.title, artistName: SEED.artist.name,
    genreName: SEED.genre.name, file: SAMPLE_MP3,
  })
  await signOut(page)
})
