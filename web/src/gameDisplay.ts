export type GameDisplaySize = { width: number; height: number }

export function gameDisplay(child: boolean, cloud: boolean, size?: GameDisplaySize | null) {
  const mode = child ? 'display.session' : cloud ? 'display.cloud' : 'display.local'
  if (!size || !Number.isInteger(size.width) || !Number.isInteger(size.height) || size.width <= 0 || size.height <= 0)
    return { mode, resolution: '', warning: '' }
  const { width, height } = size
  const small = width < 1280 || height < 720
  // Allow two physical pixels of height rounding in scaled game windows.
  const ratio = Math.abs(height - width * 9 / 16) > 2
  const warning = small && ratio ? 'display.both' : small ? 'display.small' : ratio ? 'display.ratio' : ''
  return { mode, resolution: `${width}×${height}`, warning }
}
