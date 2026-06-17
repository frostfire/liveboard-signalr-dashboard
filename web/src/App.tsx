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

        <div className="grid flex-1 place-items-center">
          <div className="w-full max-w-2xl border border-zinc-800 bg-zinc-900 p-6">
            <h2 className="text-lg font-semibold">Connection</h2>
            <p className="mt-2 text-sm text-zinc-400">{connection.detail}</p>
          </div>
        </div>
      </section>
    </main>
  )
}

export default App
