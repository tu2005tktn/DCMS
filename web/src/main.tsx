import React from 'react';
import ReactDOM from 'react-dom/client';
import { ConfigProvider, Empty, type ThemeConfig } from 'antd';
import viVN from 'antd/locale/vi_VN';
import { BrowserRouter } from 'react-router-dom';
import { AuthProvider } from './features/authentication/AuthContext';
import { CustomerAuthProvider } from './features/customer-auth/CustomerAuthContext';
import App from './app/App';
import './app/styles.css';
import './app/customer.css';
import './app/table.css';

// Kiểu bảng dùng chung (pattern Ant Design Pro): docs/specs/TABLE-STYLE.md, phần bổ sung ở app/table.css.
const theme: ThemeConfig = {
  token: { colorPrimary: '#175cd3', borderRadius: 10 },
  components: {
    Table: {
      headerBg: '#f8fafc', headerColor: '#475467', headerSplitColor: 'transparent', headerSortActiveBg: '#eef2f7',
      headerSortHoverBg: '#f1f4f9', borderColor: '#eaecf0', rowHoverBg: '#f5f8ff', rowSelectedBg: '#eef4ff',
      rowSelectedHoverBg: '#e4edff', colorText: '#344054', cellPaddingBlock: 12, cellPaddingInline: 14,
      cellPaddingBlockMD: 10, cellPaddingInlineMD: 12, cellPaddingBlockSM: 7, cellPaddingInlineSM: 10,
      headerBorderRadius: 10, footerBg: '#f8fafc', fixedHeaderSortActiveBg: '#eef2f7',
    },
  },
};

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ConfigProvider locale={viVN} theme={theme}
      renderEmpty={name => <Empty image={Empty.PRESENTED_IMAGE_SIMPLE}
        description={name === 'Table' || name === 'List' ? 'Chưa có dữ liệu' : 'Không có lựa chọn phù hợp'} />}>
      <BrowserRouter><AuthProvider><CustomerAuthProvider><App /></CustomerAuthProvider></AuthProvider></BrowserRouter>
    </ConfigProvider>
  </React.StrictMode>,
);
