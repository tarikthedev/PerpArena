import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { AuthModal } from './components/AuthModal';
import { CandleChart } from './components/CandleChart';
import { FriendsDrawer } from './components/FriendsDrawer';
import { HeaderBar } from './components/HeaderBar';
import { OrderTicket } from './components/OrderTicket';
import { ReconciliationModal } from './components/ReconciliationModal';
import { ToastStack } from './components/ToastStack';
import { TradingBlotter } from './components/TradingBlotter';
import { WatchlistSidebar } from './components/WatchlistSidebar';
import { AuthProvider } from './context/AuthContext';
import { TradingProvider } from './context/TradingContext';
import { AnalyticsPage } from './pages/AnalyticsPage';
import { CompetePage } from './pages/CompetePage';
import { LandingPage } from './pages/LandingPage';

function TerminalPage() {
  return (
    <div className="flex min-h-screen flex-col bg-[#0b0e14] lg:h-screen lg:overflow-hidden">
      <HeaderBar />

      <main className="grid flex-1 grid-cols-1 lg:min-h-0 lg:grid-cols-[260px_minmax(0,1fr)_310px] xl:grid-cols-[280px_minmax(0,1fr)_330px]">
        <div className="min-h-[260px] lg:min-h-0 lg:overflow-hidden">
          <WatchlistSidebar />
        </div>

        <div className="flex flex-col lg:min-h-0 lg:overflow-hidden">
          <div className="h-[420px] lg:h-auto lg:min-h-0 lg:flex-[3]">
            <CandleChart />
          </div>
          <div className="h-[300px] lg:h-auto lg:min-h-0 lg:flex-[2]">
            <TradingBlotter />
          </div>
        </div>

        <div className="lg:min-h-0 lg:overflow-hidden">
          <OrderTicket />
        </div>
      </main>

      <FriendsDrawer />
    </div>
  );
}

export function App() {
  return (
    <AuthProvider>
      <TradingProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/" element={<LandingPage />} />
            <Route path="/terminal" element={<TerminalPage />} />
            <Route path="/compete" element={<CompetePage />} />
            <Route path="/analytics" element={<AnalyticsPage />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
          <AuthModal />
          <ReconciliationModal />
          <ToastStack />
        </BrowserRouter>
      </TradingProvider>
    </AuthProvider>
  );
}

export default App;
