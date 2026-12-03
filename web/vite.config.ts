import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  // Backend CORS'u yalnızca bu adrese izin veriyor; port değişirse orası da güncellenmeli.
  build: {
    rolldownOptions: {
      output: {
        // antd ve react ayrı dosyalara bölünür: uygulama kodu değişince
        // tarayıcı bu büyük kütüphaneleri yeniden indirmez (önbellekte kalır).
        codeSplitting: {
          groups: [
            // antd tek parça halinde ~680 kB olduğundan alt gruplara bölünür:
            // stil motoru, rc-* bileşen altyapısı, ikonlar ve antd'nin kendisi.
            {
              name: 'vendor-antd-style',
              test: /node_modules[/]@ant-design[/](cssinjs|colors|fast-color|react-slick)/,
            },
            {
              name: 'vendor-antd-icons',
              test: /node_modules[/]@ant-design[/](icons|icons-svg)[/]/,
            },
            {
              name: 'vendor-antd-rc',
              test: /node_modules[/](@rc-component|rc-[^/]+)[/]/,
            },
            // Veri bileşenleri (tablo, tarih seçici, yükleme, seçim...) ayrı: panel sayfaları eklendikçe
            // tek antd parçası 500 kB'ı aşıyordu.
            {
              name: 'vendor-antd-data',
              test: /node_modules[/]antd[/]es[/](table|pagination|select|date-picker|calendar|time-picker|upload|tree|tree-select|cascader|transfer|list|segmented|statistic|steps|drawer|modal|result|skeleton|descriptions)[/]/,
            },
            { name: 'vendor-antd', test: /node_modules[/]antd[/]/ },
            {
              name: 'vendor-libs',
              test: /node_modules[/](zod|dayjs|@tanstack|msw)[/]/,
            },
            {
              name: 'vendor-react',
              test: /node_modules[/](react|react-dom|react-router|react-router-dom|scheduler)[/]/,
            },
          ],
        },
      },
    },
  },
  server: { port: 5173, strictPort: true },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
  },
});
