import { Link } from "react-router";
import { Logo } from "@/components/common";
import { Button } from "@/components/ui/button";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";

export function NotFoundPage() {
  useDocumentTitle("Page not found");
  return (
    <div className="flex min-h-screen flex-col items-center justify-center gap-6 px-6 text-center">
      <Logo />
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">This page doesn't exist</h1>
        <p className="mt-1.5 text-ink-muted">Check the address, or head back to your dashboard.</p>
      </div>
      <Button asChild>
        <Link to="/">Go to dashboard</Link>
      </Button>
    </div>
  );
}
