import type { ReactNode } from 'react'

import { marketingMetadata } from '../../../../features/marketing/metadata'

/** FR-221, FR-546: metadata for /product/developers. */
export const metadata = marketingMetadata('/product/developers')

export default function Layout({ children }: { children: ReactNode }) {
  return children
}
