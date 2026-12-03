import { useEffect } from "react";

export function useDocumentTitle(title: string) {
  useEffect(() => {
    document.title = title ? `${title} | SmartSupport AI` : "SmartSupport AI";
  }, [title]);
}
