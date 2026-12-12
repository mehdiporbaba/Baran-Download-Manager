import { createRoot } from 'react-dom/client'
import './styles.css'
import { AppProvider } from './state'
import { DownloadProgressWindow } from './components/DownloadProgressWindow'

// Keep the full application's panels and services outside this entry point.
const container = document.getElementById('root')
if (!container) throw new Error('Root element not found')
const taskId = new URLSearchParams(location.search).get('task') || ''

createRoot(container).render(
  <AppProvider progressTaskId={taskId} initialProgress={window.__baranProgress}>
    <DownloadProgressWindow taskId={taskId} />
  </AppProvider>
)
