import { ElMessage } from 'element-plus'
import { bffRevoke } from '@/api/clients'

export async function logout() {
  if (await bffRevoke()) ElMessage.success('已退出')
  else ElMessage.warning('已退出本地账号，未能确认服务端会话已撤销')
}
