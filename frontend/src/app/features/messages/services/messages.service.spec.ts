import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { messagesService } from './messages.service';
import { cvsService } from '../../../core/services/cvs.service';
import api from '../../../core/services/api.service';

vi.mock('../../../core/services/api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn()
  }
}));

describe('messagesService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // MSG-FE-001
  it('getConversations_WhenCalled_ShouldCallApiGet', async () => {
    const mockResponse = { data: { success: true, data: [] } };
    (api.get as Mock).mockResolvedValue(mockResponse);

    const result = await messagesService.getConversations();

    expect(api.get).toHaveBeenCalledWith('/messages/conversations');
    expect(result).toBe(mockResponse);
  });

  // MSG-FE-002
  it('getConversationById_WhenCalled_ShouldCallApiGetWithId', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });

    await messagesService.getConversationById(7);

    expect(api.get).toHaveBeenCalledWith('/messages/conversations/7');
  });

  // MSG-FE-003
  it('getByApplicationId_WhenCalled_ShouldCallApiGet', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });

    await messagesService.getByApplicationId(12);

    expect(api.get).toHaveBeenCalledWith('/messages/by-application/12');
  });

  // MSG-FE-004
  it('sendMessage_WhenCalled_ShouldPostBody', async () => {
    (api.post as Mock).mockResolvedValue({ data: {} });
    const data = { conversationId: 7, content: 'Hi' };

    await messagesService.sendMessage(data);

    expect(api.post).toHaveBeenCalledWith('/messages/send', data);
  });

  // MSG-FE-005
  it('markAsRead_WhenCalled_ShouldPostRead', async () => {
    (api.post as Mock).mockResolvedValue({ data: {} });

    await messagesService.markAsRead(7);

    expect(api.post).toHaveBeenCalledWith('/messages/conversations/7/read');
  });

  // MSG-FE-006
  it('shortlistAndChat_WhenCalled_ShouldPostBody', async () => {
    (api.post as Mock).mockResolvedValue({ data: {} });
    const data = { applicationId: 12, initialMessage: 'Hẹn bạn trao đổi' };

    await messagesService.shortlistAndChat(data);

    expect(api.post).toHaveBeenCalledWith('/messages/shortlist-and-chat', data);
  });

  // MSG-FE-007
  it('getOrCreateDirectConversation_WhenCalled_ShouldPostCandidate', async () => {
    (api.post as Mock).mockResolvedValue({ data: {} });

    await messagesService.getOrCreateDirectConversation(30);

    expect(api.post).toHaveBeenCalledWith('/messages/get-or-create-direct', { candidateUserId: 30 });
  });

  // MSG-FE-008
  it('getOrCreateDirectChat_WhenCalled_ShouldReturnData', async () => {
    const mockResponse = { data: { success: true, data: { conversationId: 9 } } };
    (api.post as Mock).mockResolvedValue(mockResponse);

    const result = await cvsService.getOrCreateDirectChat(30, 5);

    expect(api.post).toHaveBeenCalledWith('/messages/get-or-create-direct', { candidateUserId: 30, jobId: 5 });
    expect(result).toEqual(mockResponse.data);
  });
});
