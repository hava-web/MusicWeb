import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { fetchIsLiked, likeTrack, unlikeTrack } from '../api/library'
import { navigate } from '../app/router'
import { useAuth } from '../auth/AuthProvider'
import { Icon } from './Icon'

/** Like toggle for one track. Guests go to /login and send no request. */
export function HeartButton({ trackId, disabled = false }: { trackId: string | null; disabled?: boolean }) {
  const { status } = useAuth()
  const qc = useQueryClient()
  const signedIn = status === 'signedIn'
  const key = ['liked-state', trackId]
  const state = useQuery({ queryKey: key, queryFn: () => fetchIsLiked(trackId as string), enabled: signedIn && trackId !== null })
  const liked = signedIn && state.data === true
  const toggle = useMutation({
    mutationFn: async (like: boolean) => {
      const r = await (like ? likeTrack(trackId as string) : unlikeTrack(trackId as string))
      if (r.status !== 204) throw new Error(String(r.status))
      return like
    },
    onSuccess: async (like) => {
      qc.setQueryData(key, like)
      await qc.invalidateQueries({ queryKey: ['liked'] })
    },
  })

  const click = () => {
    if (trackId === null) return
    if (!signedIn) return navigate('/login')
    toggle.mutate(!liked)
  }
  return (
    <button className={`icon-btn${liked ? ' icon-btn--on' : ''}`} aria-label="Thích" aria-pressed={liked}
      disabled={disabled || trackId === null || toggle.isPending} onClick={click}>
      <Icon name="heart" />
    </button>
  )
}
