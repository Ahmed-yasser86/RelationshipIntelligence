import { useEffect, useState } from "react";
import { Navigate } from "react-router-dom";
import { useAuth } from "@/lib/auth";
import { ApiError } from "@/lib/api";

/**
 * Opens the recruiter demo workspace. The server issues the demo session
 * (POST /api/Account/PostDemoLogin) so no demo credentials ship in the bundle.
 */
export function DemoLogin() {
  const { user, ready, demoLogin } = useAuth();
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!ready || user) return;
    let cancelled = false;
    demoLogin().catch((err) => {
      if (cancelled) return;
      setError(err instanceof ApiError ? err.body || err.message : "Demo sign-in failed.");
    });
    return () => {
      cancelled = true;
    };
  }, [ready, user, demoLogin]);

  if (user) return <Navigate to="/" replace />;

  return (
    <div className="mx-auto flex min-h-screen w-full max-w-sm flex-col justify-center px-6">
      <h1 className="text-2xl font-semibold tracking-tight">Opening demo…</h1>
      <p className="mt-2 text-sm text-muted-foreground">
        Signing you into the recruiter demo workspace.
      </p>
      {error && (
        <p className="mt-4 text-sm text-destructive" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
