import React from 'react'
import { AuthStore } from './stores/AuthStore'
import { LayoutStore } from './stores/LayoutStore'
import { ConfigStore } from './stores/ConfigStore'

function Stores({ children }) {
  return (
    <ConfigStore>
    <LayoutStore>
        <AuthStore>
        {children}
        </AuthStore>
    </LayoutStore>
    </ConfigStore>
  )
}

export default Stores