/** Artwork square (or circle). Shows the image when `src` is given, else a token-coloured placeholder initial. */
export function Cover({ title, round = false, size = 'md', src = null }: {
  title: string; round?: boolean; size?: 'sm' | 'md' | 'lg'; src?: string | null
}) {
  return (
    <div className={`cover cover--${size}${round ? ' cover--round' : ''}`} aria-hidden="true">
      {src ? <img className="cover__img" src={src} alt="" loading="lazy" /> : title.trim().charAt(0).toUpperCase()}
    </div>
  )
}
