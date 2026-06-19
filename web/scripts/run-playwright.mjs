import { spawn } from 'node:child_process'

const isWindows = process.platform === 'win32'

function runNpx(args, options) {
  return isWindows
    ? spawn('cmd.exe', ['/d', '/s', '/c', 'npx', ...args], options)
    : spawn('npx', args, options)
}

const vite = runNpx(['vite', '--host', 'localhost'], {
  env: {
    ...process.env,
    VITE_API_BASE_URL: process.env.VITE_API_BASE_URL ?? 'http://localhost:5080',
  },
  stdio: ['ignore', 'ignore', 'ignore'],
})

async function waitForServer() {
  const deadline = Date.now() + 30_000
  while (Date.now() < deadline) {
    try {
      const response = await fetch('http://localhost:5173')
      if (response.ok) {
        return
      }
    } catch {
      await new Promise((resolve) => setTimeout(resolve, 250))
    }
  }

  throw new Error('Vite dev server did not start.')
}

async function stopVite() {
  if (vite.exitCode !== null) {
    return
  }

  const stopped = new Promise((resolve) => {
    vite.once('exit', resolve)
  })

  if (vite.pid && process.platform === 'win32') {
    await new Promise((resolve) => {
      const taskkill = spawn('taskkill', ['/pid', String(vite.pid), '/t', '/f'], { stdio: 'ignore' })
      taskkill.once('exit', resolve)
    })
  } else {
    vite.kill('SIGTERM')
  }

  await Promise.race([stopped, new Promise((resolve) => setTimeout(resolve, 5_000))])
}

try {
  await waitForServer()
  const test = runNpx(['playwright', 'test'], { stdio: 'inherit' })
  const code = await new Promise((resolve) => test.on('exit', resolve))
  await stopVite()
  process.exit(Number(code ?? 1))
} catch (error) {
  await stopVite()
  console.error(error)
  process.exit(1)
}
