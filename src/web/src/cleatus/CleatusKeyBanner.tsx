import { useEffect, useState } from "react";

import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { CleatApiError, fetchCleatStatus, type CleatKeyStatus } from "./api/cleat";

export function CleatusKeyBanner(): React.JSX.Element | null {
  const [status, setStatus] = useState<CleatKeyStatus | null>(null);
  const [error, setError] = useState<CleatApiError | null>(null);

  useEffect(() => {
    let cancelled = false;
    void fetchCleatStatus()
      .then((result) => {
        if (!cancelled) {
          setStatus(result);
        }
      })
      .catch((err) => {
        if (!cancelled && err instanceof CleatApiError) {
          setError(err);
        }
      });
    return () => {
      cancelled = true;
    };
  }, []);

  if (error?.isExpiredKey) {
    return (
      <Alert variant="destructive">
        <AlertTitle>CLEATUS API key expired</AlertTitle>
        <AlertDescription>
          CLEATUS API key expired, renew in CLEATUS and update Key Vault.
        </AlertDescription>
      </Alert>
    );
  }

  if (status?.expired) {
    return (
      <Alert variant="destructive">
        <AlertTitle>CLEATUS API key expired</AlertTitle>
        <AlertDescription>
          {status.message ??
            "CLEATUS API key expired, renew in CLEATUS and update Key Vault."}
        </AlertDescription>
      </Alert>
    );
  }

  if (status?.warnWithin30Days && status.message) {
    return (
      <Alert>
        <AlertTitle>CLEATUS API key expires soon</AlertTitle>
        <AlertDescription>{status.message}</AlertDescription>
      </Alert>
    );
  }

  return null;
}
