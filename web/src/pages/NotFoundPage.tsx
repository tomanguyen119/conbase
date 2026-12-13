import { Link } from 'react-router-dom';
import { EmptyState } from '../design-system';
export default function NotFoundPage() {
  return <EmptyState title="Không tìm thấy trang" description="Đường dẫn không tồn tại hoặc chức năng chưa được triển khai." action={<Link to="/" className="font-medium text-primary hover:underline">Về bảng điều khiển</Link>} />;
}
