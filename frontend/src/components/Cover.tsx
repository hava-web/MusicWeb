/**
 * The backend exposes only CoverKey / ImageKey (a storage key) and no public image URL endpoint,
 * so a token-coloured placeholder is rendered. Swap in an <img> once an endpoint exists.
 */
export function Cover({ title, round = false, size = 'md' }: { title: string; round?: boolean; size?: 'sm' | 'md' | 'lg' }) {
  return (
    <div className={`cover cover--${size}${round ? ' cover--round' : ''}`} aria-hidden="true">
      {title.trim().charAt(0).toUpperCase()}
    </div>
  )
}
