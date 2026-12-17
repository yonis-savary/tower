import { createRouter, createWebHistory } from 'vue-router'
import AppLayout from './components/AppLayout.vue'
import AutomationView from './views/AutomationView.vue'
import { useAuthStore } from './stores/auth'
import HelpView from './views/HelpView.vue'
import HistoryView from './views/HistoryView.vue'
import HomeView from './views/HomeView.vue'
import JiraView from './views/JiraView.vue'
import LoginView from './views/LoginView.vue'
import MergeRequestsView from './views/MergeRequestsView.vue'
import RegisterView from './views/RegisterView.vue'
import SettingsView from './views/SettingsView.vue'
import TasksView from './views/TasksView.vue'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/',
      component: AppLayout,
      children: [
        { path: '', name: 'home', component: HomeView, meta: { title: 'nav.home' } },
        { path: 'tasks', name: 'tasks', component: TasksView, meta: { title: 'nav.tasks', section: 'tasks' } },
        { path: 'events', redirect: { name: 'automation', query: { tab: 'quick-actions' } } },
        { path: 'automation', name: 'automation', component: AutomationView, meta: { title: 'nav.automation' } },
        // Loaded on demand : Vue Flow is only needed here
        { path: 'automation/flows/:id', name: 'flow-editor', component: () => import('./views/FlowEditorView.vue'), meta: { title: 'nav.automation' } },
        // Not /devices : that path is the websocket of the connectors, often behind the same domain
        { path: 'connected-devices', redirect: { name: 'automation', query: { tab: 'devices' } } },
        { path: 'history', name: 'history', component: HistoryView, meta: { title: 'nav.history' } },
        { path: 'jira', name: 'jira', component: JiraView, meta: { title: 'nav.jira', section: 'jira' } },
        { path: 'merge-requests', name: 'merge-requests', component: MergeRequestsView, meta: { title: 'nav.mergeRequests', section: 'merge_requests' } },
        // Loaded on demand : markdown, highlight.js and mermaid weigh more than the rest of the application
        { path: 'diagrams', name: 'diagrams', component: () => import('./views/DiagramsView.vue'), meta: { title: 'nav.diagrams', section: 'diagrams' } },
        { path: 'diagrams/:id', name: 'diagram-editor', component: () => import('./views/DiagramEditorView.vue'), meta: { title: 'nav.diagrams', section: 'diagrams' } },
        { path: 'docs', name: 'documentation', component: () => import('./views/DocumentationView.vue'), meta: { title: 'nav.documentation', section: 'documentation' } },
        // Loaded on demand : FullCalendar is only needed here
        { path: 'agenda', name: 'agenda', component: () => import('./views/AgendaView.vue'), meta: { title: 'nav.agenda', section: 'agenda' } },
        { path: 'help', name: 'help', component: HelpView, meta: { title: 'nav.help' } },
        { path: 'settings', name: 'settings', component: SettingsView, meta: { title: 'nav.settings' } },
      ],
    },
    { path: '/login', name: 'login', component: LoginView, meta: { guestOnly: true } },
    { path: '/register', name: 'register', component: RegisterView, meta: { guestOnly: true } },
  ],
})

router.beforeEach(async (to) => {
  const auth = useAuthStore()
  await auth.loadSession()

  if (to.meta.guestOnly) return auth.user ? { name: 'home' } : true
  if (auth.user) return true

  return { name: 'login', query: to.fullPath === '/' ? {} : { redirect: to.fullPath } }
})

export default router
