import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'

const apiA = process.env.LIVEBOARD_API_A ?? 'http://localhost:5080'
const apiB = process.env.LIVEBOARD_API_B ?? 'http://localhost:5081'
const caseId = 'CASE-1001'

async function token(baseUrl, userId) {
  const response = await fetch(`${baseUrl}/auth/demo-token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ userId, orgId: 'demo-org', displayName: userId }),
  })

  if (!response.ok) {
    throw new Error(`Token request failed from ${baseUrl}: ${response.status}`)
  }

  return (await response.json()).accessToken
}

async function main() {
  const apiBToken = await token(apiB, 'scaleout-listener')
  const connection = new HubConnectionBuilder()
    .withUrl(`${apiB}/hubs/cases`, { accessTokenFactory: () => apiBToken })
    .configureLogging(LogLevel.Warning)
    .build()
  connection.on('PresenceChanged', () => {})
  connection.on('CaseTransitioned', () => {})
  connection.on('EditConflict', () => {})
  const received = new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error('Timed out waiting for cross-instance CaseUpdated')), 10000)
    connection.on('CaseUpdated', (message) => {
      if (message.caseId === caseId) {
        clearTimeout(timeout)
        resolve(message)
      }
    })
  })

  await connection.start()
  await connection.invoke('JoinCase', caseId, null)

  const apiAToken = await token(apiA, 'scaleout-publisher')
  const publish = await fetch(`${apiA}/cases/simulate`, {
    method: 'POST',
    headers: { Authorization: `Bearer ${apiAToken}` },
  })

  if (!publish.ok) {
    throw new Error(`Simulate request failed from ${apiA}: ${publish.status}`)
  }

  const message = await received
  await connection.stop()
  console.log(`cross-instance fan-out ok: ${message.caseId} ${message.lastEventId}`)
}

await main()
