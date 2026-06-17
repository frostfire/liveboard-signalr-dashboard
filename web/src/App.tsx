function App() {
  return (
    <main className="min-h-screen bg-zinc-950 text-zinc-100">
      <section className="mx-auto flex min-h-screen w-full max-w-6xl flex-col gap-8 px-6 py-8">
        <header className="flex items-center justify-between border-b border-zinc-800 pb-4">
          <h1 className="text-xl font-semibold">LiveBoard</h1>
          <span className="rounded bg-zinc-900 px-3 py-1 text-sm text-zinc-300">
            offline
          </span>
        </header>

        <div className="grid flex-1 place-items-center">
          <div className="w-full max-w-2xl border border-zinc-800 bg-zinc-900 p-6">
            <h2 className="text-lg font-semibold">Connection</h2>
            <p className="mt-2 text-sm text-zinc-400">
              Waiting for the SignalR connection manager.
            </p>
          </div>
        </div>
      </section>
    </main>
  )
}

export default App
