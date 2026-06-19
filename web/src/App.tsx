import { useLiveBoardConnection } from './realtime/useLiveBoardConnection'

const statusClassNames = {
  connected: 'bg-emerald-950 text-emerald-200 ring-emerald-800',
  reconnecting: 'bg-amber-950 text-amber-200 ring-amber-800',
  offline: 'bg-zinc-900 text-zinc-300 ring-zinc-800',
}

function App() {
  const connection = useLiveBoardConnection()

  return (
    <main className="min-h-screen bg-zinc-950 text-zinc-100">
      <section className="mx-auto flex min-h-screen w-full max-w-6xl flex-col gap-8 px-6 py-8">
        <header className="flex items-center justify-between border-b border-zinc-800 pb-4">
          <h1 className="text-xl font-semibold">LiveBoard</h1>
          <span
            className={`rounded px-3 py-1 text-sm ring-1 ${statusClassNames[connection.status]}`}
          >
            {connection.status}
          </span>
        </header>

        <div className="grid gap-6 lg:grid-cols-[1.2fr_0.8fr]">
          <section className="border border-zinc-800 bg-zinc-900 p-5">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <div>
                <h2 className="text-lg font-semibold">{connection.snapshot?.title ?? connection.caseId}</h2>
                <p className="mt-1 text-sm text-zinc-400">{connection.detail}</p>
              </div>
              <button
                className="border border-emerald-700 bg-emerald-950 px-3 py-2 text-sm font-medium text-emerald-100 disabled:cursor-not-allowed disabled:opacity-50"
                disabled={connection.status !== 'connected'}
                onClick={() => void connection.simulate()}
                type="button"
              >
                Simulate activity
              </button>
            </div>

            <div className="mt-5 grid gap-3 sm:grid-cols-3">
              <div className="border border-zinc-800 p-3">
                <div className="text-xs uppercase text-zinc-500">Status</div>
                <div className="mt-1 font-medium">{connection.snapshot?.status ?? 'Waiting'}</div>
              </div>
              <div className="border border-zinc-800 p-3">
                <div className="text-xs uppercase text-zinc-500">ETag</div>
                <div className="mt-1 font-medium">{connection.snapshot?.etag ?? '-'}</div>
              </div>
              <div className="border border-zinc-800 p-3">
                <div className="text-xs uppercase text-zinc-500">Updated by</div>
                <div className="mt-1 font-medium">{connection.snapshot?.updatedByUserId ?? '-'}</div>
              </div>
            </div>

            {connection.conflict && (
              <div className="mt-5 border border-amber-700 bg-amber-950/40 p-4">
                <h3 className="text-sm font-semibold text-amber-100">
                  Changed by {connection.conflict.changedByUserId}
                </h3>
                <ul className="mt-2 space-y-1 text-sm text-amber-100/80">
                  {connection.conflict.changes.map((change) => (
                    <li key={`${change.field}-${change.after}`}>
                      {change.field}: {change.before ?? '-'} -&gt; {change.after ?? '-'}
                    </li>
                  ))}
                </ul>
              </div>
            )}

            <div className="mt-6">
              <h3 className="text-sm font-semibold uppercase text-zinc-400">Activity</h3>
              <ol className="mt-3 divide-y divide-zinc-800 border border-zinc-800">
                {connection.feed.length === 0 ? (
                  <li className="p-4 text-sm text-zinc-500">Waiting for case events.</li>
                ) : (
                  connection.feed.map((item) => (
                    <li className="p-4" key={item.eventId}>
                      <div className="text-sm font-medium">
                        {item.fromStatus} -&gt; {item.toStatus}
                      </div>
                      <div className="mt-1 text-xs text-zinc-500">
                        {item.byUserId} - {new Date(item.occurredAt).toLocaleTimeString()}
                      </div>
                    </li>
                  ))
                )}
              </ol>
            </div>
          </section>

          <div className="space-y-6">
            <section className="border border-zinc-800 bg-zinc-900 p-5">
              <div className="flex items-center justify-between gap-3">
                <h2 className="text-base font-semibold">Presence</h2>
                <div className="flex gap-2">
                  <button
                    className="border border-zinc-700 px-3 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-50"
                    disabled={connection.status !== 'connected'}
                    onClick={() => void connection.markEditing()}
                    type="button"
                  >
                    Editing
                  </button>
                  <button
                    className="border border-zinc-700 px-3 py-1.5 text-sm disabled:cursor-not-allowed disabled:opacity-50"
                    disabled={connection.status !== 'connected'}
                    onClick={() => void connection.stopEditing()}
                    type="button"
                  >
                    Stop
                  </button>
                </div>
              </div>
              <ul className="mt-4 space-y-2">
                {connection.viewers.length === 0 ? (
                  <li className="text-sm text-zinc-500">No viewers yet.</li>
                ) : (
                  connection.viewers.map((viewer) => (
                    <li className="flex items-center justify-between border border-zinc-800 p-3" key={viewer.userId}>
                      <span>
                        <span className="block text-sm font-medium">{viewer.displayName}</span>
                        <span className="text-xs text-zinc-500">{viewer.connectionCount} connection(s)</span>
                      </span>
                      <span className="text-xs text-emerald-300">{viewer.isEditing ? 'editing' : 'viewing'}</span>
                    </li>
                  ))
                )}
              </ul>
            </section>
          </div>
        </div>
      </section>
    </main>
  )
}

export default App
