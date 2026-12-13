import type { ReactNode } from 'react'

import { marketingMetadata } from '../../../../features/marketing/metadata'

/** FR-221, FR-546: metadata for /product/engine. */
export const metadata = marketingMetadata('/product/engine')

export default function Layout({ children }: { children: ReactNode }) {
  return children
}
