import { createBrowserRouter } from "react-router";
import { AppLayout } from "@/layouts/AppLayout";
import { AuthLayout } from "@/layouts/AuthLayout";
import { GuestOnly, RequireAuth } from "@/routes/guards";
import { ROLES } from "@/types/models";
import { AcceptInvitationPage } from "@/pages/auth/AcceptInvitationPage";
import { ForgotPasswordPage } from "@/pages/auth/ForgotPasswordPage";
import { LoginPage } from "@/pages/auth/LoginPage";
import { RegisterPage } from "@/pages/auth/RegisterPage";
import { ResetPasswordPage } from "@/pages/auth/ResetPasswordPage";
import { VerifyEmailPage } from "@/pages/auth/VerifyEmailPage";
import { DashboardPage } from "@/pages/DashboardPage";
import { NotFoundPage } from "@/pages/NotFoundPage";
import { OnboardingPage } from "@/pages/OnboardingPage";
import { ProfilePage } from "@/pages/ProfilePage";
import { SettingsPage } from "@/pages/SettingsPage";
import { TeamPage } from "@/pages/TeamPage";
import { BillingPage } from "@/pages/BillingPage";
import { ConversationsPage } from "@/pages/chat/ConversationsPage";
import { CustomerChatPage } from "@/pages/chat/CustomerChatPage";
import { NotificationsPage } from "@/pages/NotificationsPage";
import { TeamPerformancePage } from "@/pages/TeamPerformancePage";
import { PlatformPage } from "@/pages/platform/PlatformPage";
import { NewTicketPage } from "@/pages/tickets/NewTicketPage";
import { TicketDetailPage } from "@/pages/tickets/TicketDetailPage";
import { TicketsPage } from "@/pages/tickets/TicketsPage";
import { PortalPage } from "@/pages/portal/PortalPage";
import { AiInsightsPage } from "@/pages/AiInsightsPage";
import { HelpArticlePage, HelpCenterPage } from "@/pages/help/HelpCenterPage";
import { KnowledgeBasePage } from "@/pages/knowledge/KnowledgeBasePage";
import { KnowledgeDocumentPage } from "@/pages/knowledge/KnowledgeDocumentPage";

export const router = createBrowserRouter([
  {
    element: <AuthLayout />,
    children: [
      { path: "/login", element: <GuestOnly><LoginPage /></GuestOnly> },
      { path: "/register", element: <GuestOnly><RegisterPage /></GuestOnly> },
      { path: "/forgot-password", element: <GuestOnly><ForgotPasswordPage /></GuestOnly> },
      { path: "/reset-password", element: <ResetPasswordPage /> },
      { path: "/verify-email", element: <VerifyEmailPage /> },
      { path: "/accept-invitation", element: <GuestOnly><AcceptInvitationPage /></GuestOnly> },
    ],
  },
  { path: "/portal/:slug", element: <PortalPage /> },
  {
    path: "/onboarding",
    element: (
      <RequireAuth roles={[ROLES.BusinessAdmin]}>
        <OnboardingPage />
      </RequireAuth>
    ),
  },
  {
    path: "/",
    element: (
      <RequireAuth>
        <AppLayout />
      </RequireAuth>
    ),
    children: [
      {
        index: true,
        element: (
          <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}>
            <DashboardPage />
          </RequireAuth>
        ),
      },
      { path: "tickets", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}><TicketsPage /></RequireAuth> },
      { path: "tickets/new", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}><NewTicketPage /></RequireAuth> },
      { path: "tickets/:id", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}><TicketDetailPage /></RequireAuth> },
      { path: "notifications", element: <NotificationsPage /> },
      { path: "conversations", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent]}><ConversationsPage /></RequireAuth> },
      { path: "chat", element: <RequireAuth roles={[ROLES.Customer]}><CustomerChatPage /></RequireAuth> },
      { path: "knowledge", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent]}><KnowledgeBasePage /></RequireAuth> },
      { path: "knowledge/:id", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent]}><KnowledgeDocumentPage /></RequireAuth> },
      { path: "help", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}><HelpCenterPage /></RequireAuth> },
      { path: "help/:id", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer]}><HelpArticlePage /></RequireAuth> },
      { path: "ai", element: <RequireAuth roles={[ROLES.BusinessAdmin]}><AiInsightsPage /></RequireAuth> },
      { path: "team/performance", element: <RequireAuth roles={[ROLES.BusinessAdmin, ROLES.SupportAgent]}><TeamPerformancePage /></RequireAuth> },
      { path: "billing", element: <RequireAuth roles={[ROLES.BusinessAdmin]}><BillingPage /></RequireAuth> },
      { path: "team", element: <RequireAuth roles={[ROLES.BusinessAdmin]}><TeamPage /></RequireAuth> },
      { path: "settings", element: <RequireAuth roles={[ROLES.BusinessAdmin]}><SettingsPage /></RequireAuth> },
      { path: "platform", element: <RequireAuth roles={[ROLES.SuperAdmin]}><PlatformPage /></RequireAuth> },
      { path: "profile", element: <ProfilePage /> },
    ],
  },
  { path: "*", element: <NotFoundPage /> },
]);
