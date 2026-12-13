import { useEffect } from 'react'

import { useNavigate } from '../../../lib/navigation'
import { HomeHero } from '../components/home/home-hero'
import { PacksSection, ProofStrip, WorkflowSection } from '../components/home/home-intro-sections'
import { BuildSection, ClosingSection, ControlSection, DevelopersSection, LatestChanges } from '../components/home/home-more-sections'
import { useMarketingSignedIn } from '../marketing-session'

/**
 * FR-211 (§4.32): a signed-in user on `/` goes to `/home`. The content renders first (in the server HTML too) and the
 * redirect happens once `me` resolves non-null, so the session check never blocks a visitor.
 */
function useSignedInRedirect(to: string): void {
  const signedIn = useMarketingSignedIn()
  const navigate = useNavigate()
  useEffect(() => {
    if (signedIn) {
      void navigate({ href: to, replace: true })
    }
  }, [signedIn, to, navigate])
}

/**
 * `/` for visitors: FR-542's nine sections in order (D-1.0.0-94), with the ids hero, proof, workflow, packs, control,
 * developers, build, changes and closing (content/home.ts `homeSectionIds`). FR-545: no self-host block.
 */
export function MarketingHomePage() {
  useSignedInRedirect('/home')
  return (
    <>
      <HomeHero />
      <ProofStrip />
      <WorkflowSection />
      <PacksSection />
      <ControlSection />
      <DevelopersSection />
      <BuildSection />
      <LatestChanges />
      <ClosingSection />
    </>
  )
}
