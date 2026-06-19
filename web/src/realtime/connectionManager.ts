import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'

export type ConnectionStatus = 'connected' | 'reconnecting' | 'offline'

export type ConnectionSnapshot = {
  status: ConnectionStatus
  detail: string
}

export type DemoTokenResponse = {
  accessToken: string
  expiresAt: string
}

export type CaseSnapshot = {
  caseId: string
  orgId: string
  status: string
  etag: string
  title: string
  updatedAt: string
  updatedByUserId: string
  lastEventId: string
}

export type CaseTransitionedMessage = {
  eventId: string
  caseId: string
  orgId: string
  fromStatus: string
  toStatus: string
  byUserId: string
  occurredAt: string
}

export type PresenceUser = {
  userId: string
  displayName: string
  isEditing: boolean
  connectionCount: number
}

export type PresenceChangedMessage = {
  caseId: string
  orgId: string
  viewers: PresenceUser[]
  occurredAt: string
}

export type FieldChange = {
  field: string
  before?: string
  after?: string
}

export type EditConflictMessage = {
  eventId: string
  caseId: string
  orgId: string
  currentEtag: string
  changedByUserId: string
  changes: FieldChange[]
  occurredAt: string
}

export type CaseRealtimeEvent = {
  eventId: string
  caseId: string
  orgId: string
  type: string
  occurredAt: string
  snapshot?: CaseSnapshot
  transitioned?: CaseTransitionedMessage
  presence?: PresenceChangedMessage
  conflict?: EditConflictMessage
}

const reconnectDelays = [0, 2_000, 5_000, 10_000, 30_000]
const demoUserId = `demo-user-${crypto.randomUUID().slice(0, 8)}`

export function getApiBaseUrl(): string {
  return import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080'
}

export async function fetchDemoToken(apiBaseUrl = getApiBaseUrl()): Promise<DemoTokenResponse> {
  const response = await fetch(`${apiBaseUrl}/auth/demo-token`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      userId: demoUserId,
      orgId: 'demo-org',
      displayName: demoUserId,
    }),
  })

  if (!response.ok) {
    throw new Error(`Demo token request failed with ${response.status}`)
  }

  return (await response.json()) as DemoTokenResponse
}

export function createConnection(accessTokenFactory: () => Promise<string>): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(`${getApiBaseUrl()}/hubs/cases`, {
      accessTokenFactory,
    })
    .withAutomaticReconnect(reconnectDelays)
    .configureLogging(LogLevel.Information)
    .build()
}

export async function simulateActivity(accessToken: string, apiBaseUrl = getApiBaseUrl()): Promise<CaseRealtimeEvent> {
  const response = await fetch(`${apiBaseUrl}/cases/simulate`, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${accessToken}`,
    },
  })

  if (!response.ok) {
    throw new Error(`Simulate activity failed with ${response.status}`)
  }

  return (await response.json()) as CaseRealtimeEvent
}

export function toConnectionSnapshot(state: HubConnectionState): ConnectionSnapshot {
  switch (state) {
    case HubConnectionState.Connected:
      return {
        status: 'connected',
        detail: 'Connected to LiveBoard.',
      }
    case HubConnectionState.Reconnecting:
    case HubConnectionState.Connecting:
      return {
        status: 'reconnecting',
        detail: 'Reconnecting to LiveBoard.',
      }
    default:
      return {
        status: 'offline',
        detail: 'Live updates are offline.',
      }
  }
}
