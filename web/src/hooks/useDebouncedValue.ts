import { useEffect, useState } from 'react';

// Yazarken her tuşta sunucuya gitmemek için değeri `delayMs` sonra yansıtır.
export const useDebouncedValue = <T>(value: T, delayMs = 400): T => {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs);
    return () => clearTimeout(timer);
  }, [value, delayMs]);
  return debounced;
};
