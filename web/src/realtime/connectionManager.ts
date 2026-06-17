import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr'

export type ConnectionStatus = 'connected' | 'reconnecting' | 'offline'

export type ConnectionSnapshot = {
  status: ConnectionStatus
  detail: string
}

type DemoTokenResponse = {
  accessToken: string
  expiresAt: string
}

const reconnectDelays = [0, 2_000, 5_000, 10_000, 30_000]

export function getApiBaseUrl(): string {
  return import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080'
}

export async function fetchDemoToken(apiBaseUrl = getApiBaseUrl()): Promise<string> {
  const response = await fetch(`${apiBaseUrl}/auth/demo-token`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({}),
  })

  if (!response.ok) {
    throw new Error(`Demo token request failed with ${response.status}`)
  }

  const token = (await response.json()) as DemoTokenResponse
  return token.accessToken
}

export function createConnection(accessTokenFactory: () => Promise<string>): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(`${getApiBaseUrl()}/hubs/connection`, {
      accessTokenFactory,
    })
    .withAutomaticReconnect(reconnectDelays)
    .configureLogging(LogLevel.Information)
    .build()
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
