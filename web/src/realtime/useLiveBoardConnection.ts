import { useEffect, useMemo, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import type { ConnectionSnapshot } from './connectionManager'
import {
  createConnection,
  fetchDemoToken,
  toConnectionSnapshot,
} from './connectionManager'

export function useLiveBoardConnection(): ConnectionSnapshot {
  const [snapshot, setSnapshot] = useState<ConnectionSnapshot>(
    toConnectionSnapshot(HubConnectionState.Disconnected),
  )
  const connection = useMemo(() => createConnection(fetchDemoToken), [])

  useEffect(() => {
    let disposed = false

    connection.onreconnecting(() => {
      if (!disposed) {
        setSnapshot(toConnectionSnapshot(HubConnectionState.Reconnecting))
      }
    })

    connection.onreconnected(() => {
      if (!disposed) {
        setSnapshot(toConnectionSnapshot(HubConnectionState.Connected))
      }
    })

    connection.onclose(() => {
      if (!disposed) {
        setSnapshot(toConnectionSnapshot(HubConnectionState.Disconnected))
      }
    })

    setSnapshot(toConnectionSnapshot(HubConnectionState.Connecting))
    connection
      .start()
      .then(() => {
        if (!disposed) {
          setSnapshot(toConnectionSnapshot(HubConnectionState.Connected))
        }
      })
      .catch(() => {
        if (!disposed) {
          setSnapshot(toConnectionSnapshot(HubConnectionState.Disconnected))
        }
      })

    return () => {
      disposed = true
      void connection.stop()
    }
  }, [connection])

  return snapshot
}
