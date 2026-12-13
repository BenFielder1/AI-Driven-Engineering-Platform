import type { ReactNode } from 'react'

import { marketingMetadata } from '../../../features/marketing/metadata'

/** FR-221, FR-546: metadata for /demo. */
export const metadata = marketingMetadata('/demo')

export default function Layout({ children }: { children: ReactNode }) {
  return children
}
