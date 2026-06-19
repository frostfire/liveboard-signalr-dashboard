import { useEffect, useMemo, useRef, useState } from 'react'
import { HubConnectionState } from '@microsoft/signalr'
import type {
  CaseSnapshot,
  CaseTransitionedMessage,
  ConnectionSnapshot,
  EditConflictMessage,
  PresenceChangedMessage,
} from './connectionManager'
import {
  createConnection,
  fetchDemoToken,
  simulateActivity,
  toConnectionSnapshot,
} from './connectionManager'

export type LiveBoardState = ConnectionSnapshot & {
  caseId: string
  snapshot?: CaseSnapshot
  feed: CaseTransitionedMessage[]
  viewers: PresenceChangedMessage['viewers']
  conflict?: EditConflictMessage
  simulate: () => Promise<void>
  markEditing: () => Promise<void>
  stopEditing: () => Promise<void>
}

const demoCaseId = 'CASE-1001'

export function useLiveBoardConnection(): LiveBoardState {
  const [snapshot, setSnapshot] = useState<ConnectionSnapshot>(
    toConnectionSnapshot(HubConnectionState.Disconnected),
  )
  const lastEventId = useRef<string | undefined>(undefined)
  const [caseSnapshot, setCaseSnapshot] = useState<CaseSnapshot | undefined>()
  const [feed, setFeed] = useState<CaseTransitionedMessage[]>([])
  const [viewers, setViewers] = useState<PresenceChangedMessage['viewers']>([])
  const [conflict, setConflict] = useState<EditConflictMessage | undefined>()
  const [accessToken, setAccessToken] = useState<string>()
  const connection = useMemo(
    () =>
      createConnection(async () => {
        const token = await fetchDemoToken()
        setAccessToken(token.accessToken)
        return token.accessToken
      }),
    [],
  )

  useEffect(() => {
    let disposed = false

    connection.on('CaseUpdated', (message: CaseSnapshot) => {
      if (!disposed) {
        setCaseSnapshot(message)
        lastEventId.current = message.lastEventId
      }
    })

    connection.on('CaseTransitioned', (message: CaseTransitionedMessage) => {
      if (!disposed) {
        setFeed((current) => [message, ...current].slice(0, 12))
        lastEventId.current = message.eventId
      }
    })

    connection.on('PresenceChanged', (message: PresenceChangedMessage) => {
      if (!disposed && message.caseId === demoCaseId) {
        setViewers(message.viewers)
      }
    })

    connection.on('EditConflict', (message: EditConflictMessage) => {
      if (!disposed) {
        setConflict(message)
        lastEventId.current = message.eventId
      }
    })

    connection.on('RecoveryEvents', (events) => {
      if (disposed) {
        return
      }

      for (const event of events) {
        if (event.snapshot) {
          setCaseSnapshot(event.snapshot)
        }

        if (event.transitioned) {
          setFeed((current) => [event.transitioned, ...current].slice(0, 12))
        }

        if (event.conflict) {
          setConflict(event.conflict)
        }

        lastEventId.current = event.eventId
      }
    })

    connection.onreconnecting(() => {
      if (!disposed) {
        setSnapshot(toConnectionSnapshot(HubConnectionState.Reconnecting))
      }
    })

    connection.onreconnected(() => {
      if (!disposed) {
        setSnapshot(toConnectionSnapshot(HubConnectionState.Connected))
        void connection.invoke('JoinCase', demoCaseId, lastEventId.current)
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
          void connection.invoke('JoinCase', demoCaseId, lastEventId.current)
        }
      })
      .catch(() => {
        if (!disposed) {
          setSnapshot(toConnectionSnapshot(HubConnectionState.Disconnected))
        }
      })

    return () => {
      disposed = true
      connection.off('CaseUpdated')
      connection.off('CaseTransitioned')
      connection.off('PresenceChanged')
      connection.off('EditConflict')
      connection.off('RecoveryEvents')
      void connection.stop()
    }
  }, [connection])

  return {
    ...snapshot,
    caseId: demoCaseId,
    snapshot: caseSnapshot,
    feed,
    viewers,
    conflict,
    simulate: async () => {
      if (!accessToken) {
        return
      }

      await simulateActivity(accessToken)
    },
    markEditing: async () => {
      if (connection.state === HubConnectionState.Connected) {
        await connection.invoke('EditingHeartbeat', demoCaseId)
      }
    },
    stopEditing: async () => {
      if (connection.state === HubConnectionState.Connected) {
        await connection.invoke('StopEditing', demoCaseId)
      }
    },
  }
}
