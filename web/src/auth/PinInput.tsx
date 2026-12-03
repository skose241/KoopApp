import { Input } from 'antd';

type Props = {
  onChange?: (value: string) => void;
  /** Maskeli (nokta) gösterim; PIN için açık, SMS kodu için kapalı. */
  masked?: boolean;
  autoComplete?: string;
  disabled?: boolean;
  autoFocus?: boolean;
  // Ant Design Form.Item `value` enjekte eder; kutuları kendisi yönettiği için kullanmıyoruz
  value?: string;
};

// 6 kutulu rakam girişi (PIN ve SMS kodu için).
// Neden onInput: Input.OTP onChange'i yalnızca TÜM kutular dolunca çağırır; bir hane silinince
// form değeri eski (tam) değerde kalırdı ve kullanıcı farkında olmadan eski PIN'i gönderirdi.
// onInput her tuşta çağrıldığı için form değeri kutuların gerçek durumunu yansıtır.
export default function PinInput({
  onChange,
  masked = true,
  autoComplete,
  disabled,
  autoFocus,
}: Props) {
  return (
    <Input.OTP
      length={6}
      type={masked ? 'password' : 'text'}
      inputMode="numeric"
      autoComplete={autoComplete}
      disabled={disabled}
      autoFocus={autoFocus}
      formatter={(v) => v.replace(/\D/g, '')}
      onInput={(cells) => onChange?.(cells.join(''))}
    />
  );
}
