import { AlertCircle, CheckCircle2, Play, X } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { useAuth } from '../context/AuthContext';
import { ApiError } from '../lib/apiClient';
import { BrandLogo } from './BrandLogo';

export function AuthModal() {
  const { authModalOpen, authModalMode, closeAuthModal, login, loginDemo, register } = useAuth();
  const [mode, setMode] = useState<'login' | 'register'>(authModalMode);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [demoSubmitting, setDemoSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleDemoLogin = async () => {
    setError(null);
    setDemoSubmitting(true);
    try {
      await loginDemo();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Unable to start demo session.');
    } finally {
      setDemoSubmitting(false);
    }
  };

  useEffect(() => {
    setMode(authModalMode);
    setError(null);
  }, [authModalMode, authModalOpen]);

  if (!authModalOpen) {
    return null;
  }

  const hasMinLength = password.length >= 8;
  const hasUpper = /[A-Z]/.test(password);
  const hasLower = /[a-z]/.test(password);
  const hasDigit = /[0-9]/.test(password);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);

    try {
      if (mode === 'login') {
        await login(email, password);
      } else {
        await register(email, password);
      }
      setPassword('');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Authentication failed. Please try again.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="w-full max-w-md rounded-xl border border-[#2e3446] bg-[#131722] shadow-2xl">
        <div className="flex items-center justify-between border-b border-[#242936] px-5 py-4">
          <div className="space-y-2">
            <BrandLogo size="sm" showBadge={false} />
            <div>
              <h2 className="text-base font-semibold text-white">
                {mode === 'login' ? 'Sign In to PerpArena' : 'Create Your PerpArena Account'}
              </h2>
              <p className="mt-0.5 text-xs text-[#868993]">
                {mode === 'login'
                  ? 'Access your virtual portfolio, analytics, and live friends arena.'
                  : 'Start immediately with $100,000.00 virtual USD.'}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={closeAuthModal}
            className="cursor-pointer rounded-md p-1 text-[#868993] hover:bg-[#1e222d] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="px-5 pt-4">
          <div className="grid grid-cols-2 gap-1 rounded-lg bg-[#0b0e14] p-1">
            <button
              type="button"
              onClick={() => {
                setMode('login');
                setError(null);
              }}
              className={`cursor-pointer rounded-md py-1.5 text-xs font-semibold transition ${
                mode === 'login' ? 'bg-[#1e222d] text-white' : 'text-[#868993] hover:text-white'
              }`}
            >
              Sign In
            </button>
            <button
              type="button"
              onClick={() => {
                setMode('register');
                setError(null);
              }}
              className={`cursor-pointer rounded-md py-1.5 text-xs font-semibold transition ${
                mode === 'register' ? 'bg-[#1e222d] text-white' : 'text-[#868993] hover:text-white'
              }`}
            >
              Create Account
            </button>
          </div>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4 p-5">
          <div>
            <label className="mb-1 block text-xs font-medium text-[#a5aab5]">Email Address</label>
            <input
              type="email"
              required
              autoFocus
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              placeholder="trader@example.com"
              className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-2 text-sm text-white outline-none focus:border-[#2962ff]"
            />
          </div>

          <div>
            <label className="mb-1 block text-xs font-medium text-[#a5aab5]">Password</label>
            <input
              type="password"
              required
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              placeholder="••••••••"
              className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-2 text-sm text-white outline-none focus:border-[#2962ff]"
            />
          </div>

          {mode === 'register' && (
            <div className="grid grid-cols-2 gap-1.5 rounded-md border border-[#242936] bg-[#0b0e14] p-2.5 text-[11px]">
              <PasswordRule met={hasMinLength} label="8+ characters" />
              <PasswordRule met={hasUpper} label="Uppercase letter" />
              <PasswordRule met={hasLower} label="Lowercase letter" />
              <PasswordRule met={hasDigit} label="At least 1 digit" />
            </div>
          )}

          {error && (
            <div className="flex items-start gap-2 rounded-md border border-rose-500/35 bg-rose-500/10 p-2.5 text-xs text-rose-300">
              <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <span>{error}</span>
            </div>
          )}

          <button
            type="submit"
            disabled={submitting || demoSubmitting}
            className="w-full cursor-pointer rounded-md bg-[#2962ff] py-2.5 text-xs font-semibold text-white transition hover:bg-[#1e53e5] disabled:opacity-50"
          >
            {submitting
              ? mode === 'login'
                ? 'Signing In…'
                : 'Creating Account…'
              : mode === 'login'
                ? 'Sign In'
                : 'Create Account & Fund $100,000'}
          </button>

          <div className="relative py-1">
            <div className="absolute inset-0 flex items-center">
              <div className="w-full border-t border-[#242936]" />
            </div>
            <div className="relative flex justify-center text-[10px] uppercase">
              <span className="bg-[#131722] px-2 text-[#686d78]">or explore instantly</span>
            </div>
          </div>

          <button
            type="button"
            disabled={submitting || demoSubmitting}
            onClick={() => void handleDemoLogin()}
            className="flex w-full cursor-pointer items-center justify-center gap-2 rounded-md border border-emerald-500/40 bg-emerald-500/10 py-2.5 text-xs font-semibold text-emerald-300 transition hover:bg-emerald-500/20 disabled:opacity-50"
          >
            <Play className="h-3.5 w-3.5 fill-current" />
            {demoSubmitting ? 'Loading Demo Account…' : 'Try Demo Account (Pre-loaded Portfolio & Friends)'}
          </button>
        </form>
      </div>
    </div>
  );
}

function PasswordRule({ met, label }: { met: boolean; label: string }) {
  return (
    <div className={`flex items-center gap-1.5 ${met ? 'text-emerald-400' : 'text-[#686d78]'}`}>
      <CheckCircle2 className="h-3 w-3 shrink-0" />
      <span>{label}</span>
    </div>
  );
}
