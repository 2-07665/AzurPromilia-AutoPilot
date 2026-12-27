import { useState } from 'react'
import { Egg, MapPin, Sparkles, Zap } from 'lucide-react'
import './discoveryIcon.css'
export { categories, estimatedDiscovery, markerType, fromFarmShiny, type Category } from './discoveryFilters'
import type { Category } from './discoveryFilters'

export function FarmDiscoveryIcon() {
  return <i className="farm-discovery-icon" aria-hidden="true">
    <DiscoveryIcon kind="special"/><Zap className="farm-bolt" size={13} fill="#ffda21" stroke="#a96000" strokeWidth={1.5}/>
  </i>
}
export function portrait(kind: Category) {
  return 'https://atlas.next.invalid/icons/' + kind + '.webp'
}
export function DiscoveryIcon({ kind }: { kind: Category }) {
  const [failed, fail] = useState<Category>()
  if (kind === 'manual') return <MapPin size={16} />
  const Fallback = kind === 'egg' ? Egg : Sparkles
  return <i className={'discovery-icon discovery-badge ' + kind} aria-hidden="true">
    {kind !== 'suspect' && (kind === failed ? <Fallback/> :
      <img src={portrait(kind)} alt="" onError={() => fail(kind)} />)}
  </i>
}
